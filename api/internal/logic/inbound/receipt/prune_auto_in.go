package receipt

import (
	"api/internal/svc"
	"api/model"
	"api/pkg/code"
	"bytes"
	"context"
	"errors"
	"fmt"
	"math"
	"regexp"
	"sort"
	"strings"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readconcern"
	"go.mongodb.org/mongo-driver/mongo/writeconcern"
)

const (
	DefaultAutoInPruneBatchSize = 200
	MaxAutoInPruneBatchSize     = 1000
	AutoInArchivePrefix         = "archive_inbound_receipt_auto_in_"
	autoInQueryChunkSize        = 1000
	autoInSourceCollectionName  = "inbound_receipt"
)

var (
	autoInArchiveNamePattern = regexp.MustCompile(`^archive_inbound_receipt_auto_in_[A-Za-z0-9_-]{1,32}$`)
	autoInPruneBeijingZone   = time.FixedZone("Asia/Shanghai", 8*3600)
)

// AutoInPruneOptions 控制历史 AUTO_IN_ 入库单的体检、冷归档与分批事务修剪。
type AutoInPruneOptions struct {
	// Apply 为 false（默认）时仅执行只读体检并输出报告，不对 MongoDB 做任何写入；
	// 设为 true 时先无损归档至 ArchiveCollection 并核验归档条数，再按批次事务删除。
	Apply             bool
	ArchiveCollection string
	BatchSize         int
	Now               int64
}

// AutoInRollbackOptions 控制从归档集合无损恢复已修剪的历史 AUTO_IN_ 入库单。
type AutoInRollbackOptions struct {
	// Apply 为 false（默认）时仅做冲突检查与预览；设为 true 时分批事务回写原文档。
	Apply             bool
	ArchiveCollection string
	BatchSize         int
}

// AutoInBlockedItem 记录未通过安全门禁、被隔离保留的异常 AUTO_IN_ 入库单。
type AutoInBlockedItem struct {
	ID      string   `json:"id"`
	Code    string   `json:"code"`
	Type    string   `json:"type"`
	Status  string   `json:"status"`
	Reasons []string `json:"reasons"`
}

// AutoInInventoryAudit 伴生库存只读摸底统计（一期修剪严禁触碰 inventory 集合，
// 避免破坏历史扣库存出库单的删除与库存恢复链路）。
type AutoInInventoryAudit struct {
	TotalAutoInBatches      int64 `json:"total_auto_in_batches"`
	ReferencedByOutbound    int64 `json:"referenced_by_outbound"`
	UnreferencedOrphanCount int64 `json:"unreferenced_orphan_count"`
	Untouched               bool  `json:"untouched"`
}

// AutoInPruneReport 是体检与修剪执行后的结构化审计报告。
type AutoInPruneReport struct {
	Mode                 string               `json:"mode"`
	ExecutedAt           string               `json:"executed_at"`
	BatchID              string               `json:"batch_id"`
	ArchiveCollection    string               `json:"archive_collection"`
	BatchSize            int                  `json:"batch_size"`
	TotalInboundBefore   int64                `json:"total_inbound_before"`
	TotalInboundAfter    int64                `json:"total_inbound_after"`
	NonAutoInBefore      int64                `json:"non_auto_in_before"`
	NonAutoInAfter       int64                `json:"non_auto_in_after"`
	MatchedAutoInTotal   int64                `json:"matched_auto_in_total"`
	EarliestCreatedAt    string               `json:"earliest_created_at,omitempty"`
	LatestCreatedAt      string               `json:"latest_created_at,omitempty"`
	SafeCount            int64                `json:"safe_count"`
	BlockedCount         int64                `json:"blocked_count"`
	BlockedItems         []AutoInBlockedItem  `json:"blocked_items"`
	RefCounts            map[string]int64     `json:"ref_counts"`
	ArchivedInserted     int64                `json:"archived_inserted"`
	ArchivedAlreadyExist int64                `json:"archived_already_exist"`
	DeletedCount         int64                `json:"deleted_count"`
	RemainingAutoInAfter int64                `json:"remaining_auto_in_after"`
	BatchesCommitted     int                  `json:"batches_committed"`
	InventoryAudit       AutoInInventoryAudit `json:"inventory_audit"`
}

// AutoInRollbackReport 是从归档集合预览或执行恢复后的结构化报告。
type AutoInRollbackReport struct {
	Mode              string   `json:"mode"`
	ExecutedAt        string   `json:"executed_at"`
	ArchiveCollection string   `json:"archive_collection"`
	BatchSize         int      `json:"batch_size"`
	ArchiveTotal      int64    `json:"archive_total"`
	ToRestoreCount    int64    `json:"to_restore_count"`
	AlreadyPresent    int64    `json:"already_present"`
	ConflictCount     int64    `json:"conflict_count"`
	ConflictDetails   []string `json:"conflict_details"`
	RestoredCount     int64    `json:"restored_count"`
	BatchesCommitted  int      `json:"batches_committed"`
}

type autoInCandidate struct {
	ID       primitive.ObjectID
	IDHex    string
	Receipt  model.InboundReceipt
	RawBytes []byte
	RawDoc   bson.D
	Reasons  []string
}

type autoInArchiveRecord struct {
	ID               primitive.ObjectID `bson:"_id"`
	Code             string             `bson:"code"`
	ArchiveBatchID   string             `bson:"archive_batch_id"`
	ArchivedAt       int64              `bson:"archived_at"`
	SourceCollection string             `bson:"source_collection"`
	OriginalDoc      bson.D             `bson:"original_doc"`
}

type autoInArchiveRawEnvelope struct {
	ID               primitive.ObjectID `bson:"_id"`
	Code             string             `bson:"code"`
	ArchiveBatchID   string             `bson:"archive_batch_id"`
	ArchivedAt       int64              `bson:"archived_at"`
	SourceCollection string             `bson:"source_collection"`
	OriginalDoc      bson.Raw           `bson:"original_doc"`
}

// DefaultAutoInArchiveCollectionName 返回默认按北京时间自然日命名的归档集合名。
func DefaultAutoInArchiveCollectionName(nowUnix int64) string {
	if nowUnix <= 0 {
		nowUnix = time.Now().Unix()
	}
	day := time.Unix(nowUnix, 0).In(autoInPruneBeijingZone).Format("20060102")
	return AutoInArchivePrefix + day
}

// ValidateAutoInArchiveCollectionName 校验归档集合名，防止误写系统集合或正式业务集合。
func ValidateAutoInArchiveCollectionName(name string) error {
	trimmed := strings.TrimSpace(name)
	if !autoInArchiveNamePattern.MatchString(trimmed) {
		return fmt.Errorf("归档集合名非法 %q：必须匹配 %s<1-32位字母数字下划线连字符>", name, AutoInArchivePrefix)
	}
	return nil
}

// ValidateAutoInPruneBatchSize 归一化并校验每批事务条数。
func ValidateAutoInPruneBatchSize(batchSize int) (int, error) {
	if batchSize == 0 {
		return DefaultAutoInPruneBatchSize, nil
	}
	if batchSize < 1 || batchSize > MaxAutoInPruneBatchSize {
		return 0, fmt.Errorf("batch_size 必须在 1 到 %d 之间，当前为 %d", MaxAutoInPruneBatchSize, batchSize)
	}
	return batchSize, nil
}

func validatePruneServiceContext(svcCtx *svc.ServiceContext) error {
	if svcCtx == nil || svcCtx.DBClient == nil {
		return errors.New("MongoDB 客户端未初始化")
	}
	required := []struct {
		name string
		col  *mongo.Collection
	}{
		{"inbound_receipt", svcCtx.InboundReceiptModel},
		{"inbound_receipt_receive", svcCtx.InboundReceiptReceiveModel},
		{"supplier_transaction", svcCtx.SupplierTransactionModel},
		{"customer_transaction", svcCtx.CustomerTransactionModel},
		{"carrier_transaction", svcCtx.CarrierTransactionModel},
		{"supplier_invoice", svcCtx.SupplierInvoiceModel},
		{"customer_invoice", svcCtx.CustomerInvoiceModel},
		{"order_revision_log", svcCtx.OrderRevisionLogModel},
		{"inventory", svcCtx.InventoryModel},
		{"outbound_material", svcCtx.OutboundMaterialModel},
	}
	for _, item := range required {
		if item.col == nil {
			return fmt.Errorf("必需集合 %s 未初始化，已拒绝执行以防跳过安全门禁", item.name)
		}
	}
	return nil
}

// inspectAutoInCandidate 对单条候选 AUTO_IN_ 入库单执行全部字段不变量检查。
// 命中任意异常将返回明确阻断原因，禁止自动删除。
func inspectAutoInCandidate(r model.InboundReceipt) []string {
	reasons := make([]string, 0)
	if r.Id.IsZero() {
		reasons = append(reasons, "missing_object_id")
	}
	if !code.IsAutoInboundCode(r.Code) {
		reasons = append(reasons, fmt.Sprintf("code_prefix_mismatch:%s", strings.TrimSpace(r.Code)))
	}
	if strings.TrimSpace(r.Type) != "生产入库" {
		reasons = append(reasons, fmt.Sprintf("unexpected_type:%s", strings.TrimSpace(r.Type)))
	}
	if strings.TrimSpace(r.Status) != "入库完成" {
		reasons = append(reasons, fmt.Sprintf("unexpected_status:%s", strings.TrimSpace(r.Status)))
	}
	if !isZeroAmount(r.TotalAmount) {
		reasons = append(reasons, fmt.Sprintf("non_zero_total_amount:%.4f", r.TotalAmount))
	}
	if r.TaxableAmountMinor != 0 {
		reasons = append(reasons, fmt.Sprintf("non_zero_taxable_amount_minor:%d", r.TaxableAmountMinor))
	}
	if !isZeroAmount(r.CarrierCost) {
		reasons = append(reasons, fmt.Sprintf("non_zero_carrier_cost:%.4f", r.CarrierCost))
	}
	if !isZeroAmount(r.OtherCost) {
		reasons = append(reasons, fmt.Sprintf("non_zero_other_cost:%.4f", r.OtherCost))
	}
	if strings.TrimSpace(r.SupplierId) != "" {
		reasons = append(reasons, "non_empty_supplier_id")
	}
	if strings.TrimSpace(r.CustomerId) != "" {
		reasons = append(reasons, "non_empty_customer_id")
	}
	if strings.TrimSpace(r.OperatingEntityId) != "" {
		reasons = append(reasons, "non_empty_operating_entity_id")
	}
	if strings.TrimSpace(r.CarrierId) != "" {
		reasons = append(reasons, "non_empty_carrier_id")
	}
	ledgerStatus := strings.TrimSpace(r.LedgerStatus)
	if ledgerStatus == code.InboundLedgerStatusPosted || ledgerStatus == code.InboundLedgerStatusAdjusted {
		reasons = append(reasons, fmt.Sprintf("posted_ledger_status:%s", ledgerStatus))
	}
	if r.ApprovedAt != 0 || strings.TrimSpace(r.ApprovedBy) != "" {
		reasons = append(reasons, "has_finance_approval_metadata")
	}
	if len(r.LockFlags) > 0 {
		reasons = append(reasons, "has_lock_flags")
	}
	if len(r.Annex) > 0 {
		reasons = append(reasons, "has_annex_attachments")
	}
	for idx, m := range r.Materials {
		if !isZeroAmount(m.Price) || m.BillableAmountMinor != 0 {
			reasons = append(reasons, fmt.Sprintf("non_zero_material_price:line_%d", idx+1))
			break
		}
	}
	return reasons
}

func isZeroAmount(v float64) bool {
	return !math.IsNaN(v) && !math.IsInf(v, 0) && v == 0
}

func autoInCodeRegexFilter() bson.M {
	return bson.M{"code": bson.M{"$regex": primitive.Regex{Pattern: "^" + code.AutoInboundCodePrefix}}}
}

func nonAutoInCodeRegexFilter() bson.M {
	return bson.M{"code": bson.M{"$not": primitive.Regex{Pattern: "^" + code.AutoInboundCodePrefix}}}
}

// buildAutoInSafeDeleteFilter 构造事务内条件删除过滤器，在服务端再次强制校验全部字段不变量。
func buildAutoInSafeDeleteFilter(ids []primitive.ObjectID) bson.M {
	zeroNums := bson.A{0, int64(0), 0.0, nil}
	emptyStrs := bson.A{"", nil}
	return bson.M{
		"_id":                  bson.M{"$in": ids},
		"code":                 bson.M{"$regex": primitive.Regex{Pattern: "^" + code.AutoInboundCodePrefix}},
		"type":                 "生产入库",
		"status":               "入库完成",
		"total_amount":         bson.M{"$in": zeroNums},
		"taxable_amount_minor": bson.M{"$in": zeroNums},
		"carrier_cost":         bson.M{"$in": zeroNums},
		"other_cost":           bson.M{"$in": zeroNums},
		"supplier_id":          bson.M{"$in": emptyStrs},
		"customer_id":          bson.M{"$in": emptyStrs},
		"operating_entity_id":  bson.M{"$in": emptyStrs},
		"carrier_id":           bson.M{"$in": emptyStrs},
		"approved_at":          bson.M{"$in": zeroNums},
		"approved_by":          bson.M{"$in": emptyStrs},
		"ledger_status":        bson.M{"$nin": bson.A{code.InboundLedgerStatusPosted, code.InboundLedgerStatusAdjusted}},
		"lock_flags.0":         bson.M{"$exists": false},
		"annex.0":              bson.M{"$exists": false},
		"materials": bson.M{
			"$not": bson.M{
				"$elemMatch": bson.M{
					"$or": bson.A{
						bson.M{"price": bson.M{"$nin": zeroNums}},
						bson.M{"billable_amount_minor": bson.M{"$nin": zeroNums}},
					},
				},
			},
		},
	}
}

func pruneTransactionOptions() *options.TransactionOptions {
	return options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())
}

// PruneHistoricalAutoInReceipts 执行历史 AUTO_IN_ 入库单的体检（默认 dry-run）或受控冷归档 + 分批事务删除。
// 本操作严格限定在 inbound_receipt 集合，绝不触碰 inventory 与非 AUTO_IN_ 单据。
func PruneHistoricalAutoInReceipts(ctx context.Context, svcCtx *svc.ServiceContext, opts AutoInPruneOptions) (*AutoInPruneReport, error) {
	if err := validatePruneServiceContext(svcCtx); err != nil {
		return nil, err
	}
	batchSize, err := ValidateAutoInPruneBatchSize(opts.BatchSize)
	if err != nil {
		return nil, err
	}
	nowUnix := opts.Now
	if nowUnix <= 0 {
		nowUnix = time.Now().Unix()
	}
	archiveName := strings.TrimSpace(opts.ArchiveCollection)
	if archiveName == "" {
		archiveName = DefaultAutoInArchiveCollectionName(nowUnix)
	}
	if err = ValidateAutoInArchiveCollectionName(archiveName); err != nil {
		return nil, err
	}

	mode := "dry-run"
	if opts.Apply {
		mode = "apply"
	}
	nowTime := time.Unix(nowUnix, 0).In(autoInPruneBeijingZone)
	batchID := fmt.Sprintf("prune-auto-in-%s", nowTime.Format("20060102-150405"))

	report := &AutoInPruneReport{
		Mode:              mode,
		ExecutedAt:        nowTime.Format(time.RFC3339),
		BatchID:           batchID,
		ArchiveCollection: archiveName,
		BatchSize:         batchSize,
		BlockedItems:      make([]AutoInBlockedItem, 0),
		RefCounts: map[string]int64{
			"inbound_receipt_receive": 0,
			"supplier_transaction":    0,
			"customer_transaction":    0,
			"carrier_transaction":     0,
			"supplier_invoice":        0,
			"customer_invoice":        0,
			"order_revision_log":      0,
		},
		InventoryAudit: AutoInInventoryAudit{Untouched: true},
	}

	totalBefore, err := svcCtx.InboundReceiptModel.CountDocuments(ctx, bson.M{})
	if err != nil {
		return nil, fmt.Errorf("统计入库单总数失败: %w", err)
	}
	nonAutoInBefore, err := svcCtx.InboundReceiptModel.CountDocuments(ctx, nonAutoInCodeRegexFilter())
	if err != nil {
		return nil, fmt.Errorf("统计非 AUTO_IN_ 入库单总数失败: %w", err)
	}
	report.TotalInboundBefore = totalBefore
	report.NonAutoInBefore = nonAutoInBefore

	candidates, earliest, latest, err := scanAutoInCandidates(ctx, svcCtx.InboundReceiptModel)
	if err != nil {
		return nil, err
	}
	report.MatchedAutoInTotal = int64(len(candidates))
	if earliest > 0 {
		report.EarliestCreatedAt = time.Unix(earliest, 0).In(autoInPruneBeijingZone).Format(time.RFC3339)
	}
	if latest > 0 {
		report.LatestCreatedAt = time.Unix(latest, 0).In(autoInPruneBeijingZone).Format(time.RFC3339)
	}

	// 伴生 inventory 只读摸底（不修改 inventory）
	invAudit, err := auditAutoInCompanionInventory(ctx, svcCtx)
	if err != nil {
		return nil, err
	}
	report.InventoryAudit = invAudit

	// 7 张关联集合零引用安全门禁
	if len(candidates) > 0 {
		if err = auditAutoInCrossReferences(ctx, svcCtx, candidates, report.RefCounts); err != nil {
			return nil, err
		}
	}

	safe := make([]autoInCandidate, 0, len(candidates))
	for _, c := range candidates {
		if len(c.Reasons) > 0 {
			reasons := dedupeAndSortStrings(c.Reasons)
			report.BlockedItems = append(report.BlockedItems, AutoInBlockedItem{
				ID:      c.IDHex,
				Code:    c.Receipt.Code,
				Type:    c.Receipt.Type,
				Status:  c.Receipt.Status,
				Reasons: reasons,
			})
			continue
		}
		safe = append(safe, c)
	}
	sort.Slice(report.BlockedItems, func(i, j int) bool {
		if report.BlockedItems[i].Code != report.BlockedItems[j].Code {
			return report.BlockedItems[i].Code < report.BlockedItems[j].Code
		}
		return report.BlockedItems[i].ID < report.BlockedItems[j].ID
	})
	report.SafeCount = int64(len(safe))
	report.BlockedCount = int64(len(report.BlockedItems))

	if !opts.Apply {
		report.TotalInboundAfter = report.TotalInboundBefore
		report.NonAutoInAfter = report.NonAutoInBefore
		report.RemainingAutoInAfter = report.MatchedAutoInTotal
		return report, nil
	}

	if len(safe) > 0 {
		db := svcCtx.InboundReceiptModel.Database()
		if err = ensureCollectionExists(ctx, db, archiveName); err != nil {
			return nil, fmt.Errorf("准备归档集合 %s 失败: %w", archiveName, err)
		}
		archiveCol := db.Collection(archiveName)

		inserted, alreadyExist, err := archiveAutoInCandidates(ctx, archiveCol, safe, batchID, nowUnix, batchSize)
		if err != nil {
			return nil, err
		}
		report.ArchivedInserted = inserted
		report.ArchivedAlreadyExist = alreadyExist

		// 硬校验门禁：删除前确认全部 safe 文档已在归档集合落地
		verifiedCount, err := countArchivedByIDs(ctx, archiveCol, safe)
		if err != nil {
			return nil, fmt.Errorf("核验归档条数失败: %w", err)
		}
		if verifiedCount != int64(len(safe)) {
			return nil, fmt.Errorf("归档条数校验不通过：期望 %d 条，实际归档 %d 条，已中止删除", len(safe), verifiedCount)
		}

		// 分批事务删除（Snapshot + Majority），每批复核字段不变量与精确删除数
		deleted, committed, err := deleteAutoInCandidatesInBatches(ctx, svcCtx, safe, batchSize)
		if err != nil {
			return nil, err
		}
		report.DeletedCount = deleted
		report.BatchesCommitted = committed
	}

	totalAfter, err := svcCtx.InboundReceiptModel.CountDocuments(ctx, bson.M{})
	if err != nil {
		return nil, fmt.Errorf("复核修剪后入库单总数失败: %w", err)
	}
	nonAutoInAfter, err := svcCtx.InboundReceiptModel.CountDocuments(ctx, nonAutoInCodeRegexFilter())
	if err != nil {
		return nil, fmt.Errorf("复核修剪后非 AUTO_IN_ 入库单总数失败: %w", err)
	}
	remainingAutoIn, err := svcCtx.InboundReceiptModel.CountDocuments(ctx, autoInCodeRegexFilter())
	if err != nil {
		return nil, fmt.Errorf("复核修剪后剩余 AUTO_IN_ 数量失败: %w", err)
	}
	report.TotalInboundAfter = totalAfter
	report.NonAutoInAfter = nonAutoInAfter
	report.RemainingAutoInAfter = remainingAutoIn
	return report, nil
}

func scanAutoInCandidates(ctx context.Context, col *mongo.Collection) ([]autoInCandidate, int64, int64, error) {
	cur, err := col.Find(ctx, autoInCodeRegexFilter(), options.Find().SetSort(bson.D{{Key: "_id", Value: 1}}))
	if err != nil {
		return nil, 0, 0, fmt.Errorf("扫描历史 AUTO_IN_ 入库单失败: %w", err)
	}
	defer cur.Close(ctx)

	out := make([]autoInCandidate, 0)
	var earliest, latest int64
	for cur.Next(ctx) {
		rawCopy := append([]byte(nil), cur.Current...)
		var rawDoc bson.D
		if err = bson.Unmarshal(rawCopy, &rawDoc); err != nil {
			return nil, 0, 0, fmt.Errorf("解析原始入库单 BSON 失败: %w", err)
		}
		var receipt model.InboundReceipt
		if err = bson.Unmarshal(rawCopy, &receipt); err != nil {
			return nil, 0, 0, fmt.Errorf("解析入库单结构体失败: %w", err)
		}
		if receipt.CreatedAt > 0 {
			if earliest == 0 || receipt.CreatedAt < earliest {
				earliest = receipt.CreatedAt
			}
			if receipt.CreatedAt > latest {
				latest = receipt.CreatedAt
			}
		}
		out = append(out, autoInCandidate{
			ID:       receipt.Id,
			IDHex:    receipt.Id.Hex(),
			Receipt:  receipt,
			RawBytes: rawCopy,
			RawDoc:   rawDoc,
			Reasons:  inspectAutoInCandidate(receipt),
		})
	}
	if err = cur.Err(); err != nil {
		return nil, 0, 0, fmt.Errorf("遍历历史 AUTO_IN_ 入库单游标失败: %w", err)
	}
	return out, earliest, latest, nil
}

func auditAutoInCrossReferences(
	ctx context.Context,
	svcCtx *svc.ServiceContext,
	candidates []autoInCandidate,
	refCounts map[string]int64,
) error {
	byID := make(map[string]int, len(candidates))
	byCode := make(map[string][]int, len(candidates))
	allIDs := make([]string, 0, len(candidates))
	allCodes := make([]string, 0, len(candidates))

	for i, c := range candidates {
		if c.IDHex != "" {
			byID[c.IDHex] = i
			allIDs = append(allIDs, c.IDHex)
		}
		trimmedCode := strings.TrimSpace(c.Receipt.Code)
		if trimmedCode != "" {
			byCode[trimmedCode] = append(byCode[trimmedCode], i)
			allCodes = append(allCodes, trimmedCode)
		}
	}

	markID := func(idHex, reason string) {
		if idx, ok := byID[strings.TrimSpace(idHex)]; ok {
			candidates[idx].Reasons = append(candidates[idx].Reasons, reason)
		}
	}
	markCode := func(docCode, reason string) {
		for _, idx := range byCode[strings.TrimSpace(docCode)] {
			candidates[idx].Reasons = append(candidates[idx].Reasons, reason)
		}
	}

	// 1. inbound_receipt_receive
	for _, idChunk := range chunkStrings(allIDs, autoInQueryChunkSize) {
		cur, err := svcCtx.InboundReceiptReceiveModel.Find(
			ctx,
			bson.M{"inbound_receipt_id": bson.M{"$in": idChunk}},
			options.Find().SetProjection(bson.M{"inbound_receipt_id": 1}),
		)
		if err != nil {
			return fmt.Errorf("核查 inbound_receipt_receive 引用失败: %w", err)
		}
		for cur.Next(ctx) {
			var row struct {
				InboundReceiptId string `bson:"inbound_receipt_id"`
			}
			if decErr := cur.Decode(&row); decErr != nil {
				_ = cur.Close(ctx)
				return fmt.Errorf("解析 inbound_receipt_receive 引用失败: %w", decErr)
			}
			refCounts["inbound_receipt_receive"]++
			markID(row.InboundReceiptId, "referenced_by:inbound_receipt_receive")
		}
		if err = cur.Err(); err != nil {
			_ = cur.Close(ctx)
			return err
		}
		_ = cur.Close(ctx)
	}

	// 2. supplier_transaction
	if err := auditPartnerTransactionRefs(ctx, svcCtx.SupplierTransactionModel, "supplier_transaction", allIDs, allCodes, refCounts, markID, markCode); err != nil {
		return err
	}

	// 3. carrier_transaction
	if err := auditPartnerTransactionRefs(ctx, svcCtx.CarrierTransactionModel, "carrier_transaction", allIDs, allCodes, refCounts, markID, markCode); err != nil {
		return err
	}

	// 4. customer_transaction
	for start := 0; start < len(allIDs) || start < len(allCodes); start += autoInQueryChunkSize {
		orClauses := make(bson.A, 0, 3)
		if idChunk := sliceStrings(allIDs, start, autoInQueryChunkSize); len(idChunk) > 0 {
			orClauses = append(orClauses, bson.M{"source_id": bson.M{"$in": idChunk}})
		}
		if codeChunk := sliceStrings(allCodes, start, autoInQueryChunkSize); len(codeChunk) > 0 {
			orClauses = append(orClauses,
				bson.M{"source_code": bson.M{"$in": codeChunk}},
				bson.M{"order_code": bson.M{"$in": codeChunk}},
			)
		}
		if len(orClauses) == 0 {
			break
		}
		cur, err := svcCtx.CustomerTransactionModel.Find(
			ctx,
			bson.M{"$or": orClauses},
			options.Find().SetProjection(bson.M{"source_id": 1, "source_code": 1, "order_code": 1}),
		)
		if err != nil {
			return fmt.Errorf("核查 customer_transaction 引用失败: %w", err)
		}
		for cur.Next(ctx) {
			var row struct {
				SourceId   string `bson:"source_id"`
				SourceCode string `bson:"source_code"`
				OrderCode  string `bson:"order_code"`
			}
			if decErr := cur.Decode(&row); decErr != nil {
				_ = cur.Close(ctx)
				return fmt.Errorf("解析 customer_transaction 引用失败: %w", decErr)
			}
			refCounts["customer_transaction"]++
			markID(row.SourceId, "referenced_by:customer_transaction")
			markCode(row.SourceCode, "referenced_by:customer_transaction")
			markCode(row.OrderCode, "referenced_by:customer_transaction")
		}
		if err = cur.Err(); err != nil {
			_ = cur.Close(ctx)
			return err
		}
		_ = cur.Close(ctx)
	}

	// 5. supplier_invoice & 6. customer_invoice
	if err := auditInvoiceRelatedCodeRefs(ctx, svcCtx.SupplierInvoiceModel, "supplier_invoice", allCodes, refCounts, markCode); err != nil {
		return err
	}
	if err := auditInvoiceRelatedCodeRefs(ctx, svcCtx.CustomerInvoiceModel, "customer_invoice", allCodes, refCounts, markCode); err != nil {
		return err
	}

	// 7. order_revision_log
	for start := 0; start < len(allIDs) || start < len(allCodes); start += autoInQueryChunkSize {
		orClauses := make(bson.A, 0, 2)
		if idChunk := sliceStrings(allIDs, start, autoInQueryChunkSize); len(idChunk) > 0 {
			orClauses = append(orClauses, bson.M{"doc_id": bson.M{"$in": idChunk}})
		}
		if codeChunk := sliceStrings(allCodes, start, autoInQueryChunkSize); len(codeChunk) > 0 {
			orClauses = append(orClauses, bson.M{"doc_code": bson.M{"$in": codeChunk}})
		}
		if len(orClauses) == 0 {
			break
		}
		cur, err := svcCtx.OrderRevisionLogModel.Find(
			ctx,
			bson.M{"$or": orClauses},
			options.Find().SetProjection(bson.M{"doc_id": 1, "doc_code": 1}),
		)
		if err != nil {
			return fmt.Errorf("核查 order_revision_log 引用失败: %w", err)
		}
		for cur.Next(ctx) {
			var row struct {
				DocId   string `bson:"doc_id"`
				DocCode string `bson:"doc_code"`
			}
			if decErr := cur.Decode(&row); decErr != nil {
				_ = cur.Close(ctx)
				return fmt.Errorf("解析 order_revision_log 引用失败: %w", decErr)
			}
			refCounts["order_revision_log"]++
			markID(row.DocId, "referenced_by:order_revision_log")
			markCode(row.DocCode, "referenced_by:order_revision_log")
		}
		if err = cur.Err(); err != nil {
			_ = cur.Close(ctx)
			return err
		}
		_ = cur.Close(ctx)
	}

	return nil
}

func auditPartnerTransactionRefs(
	ctx context.Context,
	col *mongo.Collection,
	name string,
	allIDs, allCodes []string,
	refCounts map[string]int64,
	markID, markCode func(string, string),
) error {
	for start := 0; start < len(allIDs) || start < len(allCodes); start += autoInQueryChunkSize {
		orClauses := make(bson.A, 0, 2)
		if idChunk := sliceStrings(allIDs, start, autoInQueryChunkSize); len(idChunk) > 0 {
			orClauses = append(orClauses, bson.M{"source_id": bson.M{"$in": idChunk}})
		}
		if codeChunk := sliceStrings(allCodes, start, autoInQueryChunkSize); len(codeChunk) > 0 {
			orClauses = append(orClauses, bson.M{"source_code": bson.M{"$in": codeChunk}})
		}
		if len(orClauses) == 0 {
			break
		}
		cur, err := col.Find(
			ctx,
			bson.M{"$or": orClauses},
			options.Find().SetProjection(bson.M{"source_id": 1, "source_code": 1}),
		)
		if err != nil {
			return fmt.Errorf("核查 %s 引用失败: %w", name, err)
		}
		for cur.Next(ctx) {
			var row struct {
				SourceId   string `bson:"source_id"`
				SourceCode string `bson:"source_code"`
			}
			if decErr := cur.Decode(&row); decErr != nil {
				_ = cur.Close(ctx)
				return fmt.Errorf("解析 %s 引用失败: %w", name, decErr)
			}
			refCounts[name]++
			reason := "referenced_by:" + name
			markID(row.SourceId, reason)
			markCode(row.SourceCode, reason)
		}
		if err = cur.Err(); err != nil {
			_ = cur.Close(ctx)
			return err
		}
		_ = cur.Close(ctx)
	}
	return nil
}

func auditInvoiceRelatedCodeRefs(
	ctx context.Context,
	col *mongo.Collection,
	name string,
	allCodes []string,
	refCounts map[string]int64,
	markCode func(string, string),
) error {
	for _, codeChunk := range chunkStrings(allCodes, autoInQueryChunkSize) {
		cur, err := col.Find(
			ctx,
			bson.M{"related_codes": bson.M{"$in": codeChunk}},
			options.Find().SetProjection(bson.M{"related_codes": 1}),
		)
		if err != nil {
			return fmt.Errorf("核查 %s 引用失败: %w", name, err)
		}
		for cur.Next(ctx) {
			var row struct {
				RelatedCodes []string `bson:"related_codes"`
			}
			if decErr := cur.Decode(&row); decErr != nil {
				_ = cur.Close(ctx)
				return fmt.Errorf("解析 %s 引用失败: %w", name, decErr)
			}
			refCounts[name]++
			reason := "referenced_by:" + name
			for _, rc := range row.RelatedCodes {
				markCode(rc, reason)
			}
		}
		if err = cur.Err(); err != nil {
			_ = cur.Close(ctx)
			return err
		}
		_ = cur.Close(ctx)
	}
	return nil
}

func auditAutoInCompanionInventory(ctx context.Context, svcCtx *svc.ServiceContext) (AutoInInventoryAudit, error) {
	audit := AutoInInventoryAudit{Untouched: true}
	cur, err := svcCtx.InventoryModel.Find(
		ctx,
		bson.M{"receipt_code": bson.M{"$regex": primitive.Regex{Pattern: "^" + code.AutoInboundCodePrefix}}},
		options.Find().SetProjection(bson.M{"_id": 1}),
	)
	if err != nil {
		return audit, fmt.Errorf("统计伴生 AUTO_IN_ 库存批次失败: %w", err)
	}
	defer cur.Close(ctx)

	invIDs := make([]string, 0)
	invSet := make(map[string]struct{})
	for cur.Next(ctx) {
		var row struct {
			ID primitive.ObjectID `bson:"_id"`
		}
		if err = cur.Decode(&row); err != nil {
			return audit, fmt.Errorf("解析伴生 AUTO_IN_ 库存 ID 失败: %w", err)
		}
		hex := row.ID.Hex()
		invIDs = append(invIDs, hex)
		invSet[hex] = struct{}{}
	}
	if err = cur.Err(); err != nil {
		return audit, err
	}
	audit.TotalAutoInBatches = int64(len(invIDs))
	if len(invIDs) == 0 {
		return audit, nil
	}

	referenced := make(map[string]struct{})
	for _, chunk := range chunkStrings(invIDs, autoInQueryChunkSize) {
		mCur, mErr := svcCtx.OutboundMaterialModel.Find(
			ctx,
			bson.M{"inventorys.inventory_id": bson.M{"$in": chunk}},
			options.Find().SetProjection(bson.M{"inventorys.inventory_id": 1}),
		)
		if mErr != nil {
			return audit, fmt.Errorf("统计 outbound_material 对伴生库存的引用失败: %w", mErr)
		}
		for mCur.Next(ctx) {
			var row struct {
				Inventorys []struct {
					InventoryId string `bson:"inventory_id"`
				} `bson:"inventorys"`
			}
			if decErr := mCur.Decode(&row); decErr != nil {
				_ = mCur.Close(ctx)
				return audit, fmt.Errorf("解析 outbound_material 库存引用失败: %w", decErr)
			}
			for _, alloc := range row.Inventorys {
				if _, ok := invSet[alloc.InventoryId]; ok {
					referenced[alloc.InventoryId] = struct{}{}
				}
			}
		}
		if err = mCur.Err(); err != nil {
			_ = mCur.Close(ctx)
			return audit, err
		}
		_ = mCur.Close(ctx)
	}
	audit.ReferencedByOutbound = int64(len(referenced))
	audit.UnreferencedOrphanCount = audit.TotalAutoInBatches - audit.ReferencedByOutbound
	return audit, nil
}

func ensureCollectionExists(ctx context.Context, db *mongo.Database, name string) error {
	err := db.CreateCollection(ctx, name)
	if err == nil {
		return nil
	}
	var cmdErr mongo.CommandError
	if errors.As(err, &cmdErr) && cmdErr.Code == 48 {
		return nil
	}
	if strings.Contains(strings.ToLower(err.Error()), "already exists") {
		return nil
	}
	return err
}

func archiveAutoInCandidates(
	ctx context.Context,
	archiveCol *mongo.Collection,
	safe []autoInCandidate,
	batchID string,
	nowUnix int64,
	batchSize int,
) (inserted int64, alreadyExist int64, err error) {
	for start := 0; start < len(safe); start += batchSize {
		end := start + batchSize
		if end > len(safe) {
			end = len(safe)
		}
		chunk := safe[start:end]
		ids := make([]primitive.ObjectID, 0, len(chunk))
		for _, c := range chunk {
			ids = append(ids, c.ID)
		}

		// 检查本批是否已有归档记录（支持中断后安全幂等续跑；若内容不一致立即中止）
		existingByID := make(map[primitive.ObjectID][]byte)
		cur, findErr := archiveCol.Find(ctx, bson.M{"_id": bson.M{"$in": ids}})
		if findErr != nil {
			return inserted, alreadyExist, fmt.Errorf("查询归档集合现有记录失败: %w", findErr)
		}
		for cur.Next(ctx) {
			var env autoInArchiveRawEnvelope
			if decErr := cur.Decode(&env); decErr != nil {
				_ = cur.Close(ctx)
				return inserted, alreadyExist, fmt.Errorf("解析归档集合现有记录失败: %w", decErr)
			}
			existingByID[env.ID] = append([]byte(nil), env.OriginalDoc...)
		}
		if curErr := cur.Err(); curErr != nil {
			_ = cur.Close(ctx)
			return inserted, alreadyExist, curErr
		}
		_ = cur.Close(ctx)

		toInsert := make([]interface{}, 0, len(chunk))
		for _, c := range chunk {
			if existingRaw, exists := existingByID[c.ID]; exists {
				if !bytes.Equal(existingRaw, c.RawBytes) {
					return inserted, alreadyExist, fmt.Errorf(
						"归档集合已存在同 _id[%s] 但内容不一致的记录，已中止归档与删除",
						c.IDHex,
					)
				}
				alreadyExist++
				continue
			}
			toInsert = append(toInsert, autoInArchiveRecord{
				ID:               c.ID,
				Code:             c.Receipt.Code,
				ArchiveBatchID:   batchID,
				ArchivedAt:       nowUnix,
				SourceCollection: autoInSourceCollectionName,
				OriginalDoc:      c.RawDoc,
			})
		}
		if len(toInsert) == 0 {
			continue
		}
		res, insErr := archiveCol.InsertMany(ctx, toInsert)
		if insErr != nil {
			return inserted, alreadyExist, fmt.Errorf("写入归档集合批次[%d:%d]失败: %w", start, end, insErr)
		}
		if len(res.InsertedIDs) != len(toInsert) {
			return inserted, alreadyExist, fmt.Errorf("归档写入数量不匹配：期望 %d，实际 %d", len(toInsert), len(res.InsertedIDs))
		}
		inserted += int64(len(res.InsertedIDs))
	}
	return inserted, alreadyExist, nil
}

func countArchivedByIDs(ctx context.Context, archiveCol *mongo.Collection, safe []autoInCandidate) (int64, error) {
	var total int64
	for start := 0; start < len(safe); start += autoInQueryChunkSize {
		end := start + autoInQueryChunkSize
		if end > len(safe) {
			end = len(safe)
		}
		ids := make([]primitive.ObjectID, 0, end-start)
		for _, c := range safe[start:end] {
			ids = append(ids, c.ID)
		}
		cnt, err := archiveCol.CountDocuments(ctx, bson.M{
			"_id":               bson.M{"$in": ids},
			"source_collection": autoInSourceCollectionName,
		})
		if err != nil {
			return 0, err
		}
		total += cnt
	}
	return total, nil
}

func deleteAutoInCandidatesInBatches(
	ctx context.Context,
	svcCtx *svc.ServiceContext,
	safe []autoInCandidate,
	batchSize int,
) (deleted int64, batchesCommitted int, err error) {
	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		return 0, 0, fmt.Errorf("开启 MongoDB 事务会话失败: %w", err)
	}
	defer session.EndSession(ctx)

	for start := 0; start < len(safe); start += batchSize {
		end := start + batchSize
		if end > len(safe) {
			end = len(safe)
		}
		batchIDs := make([]primitive.ObjectID, 0, end-start)
		for _, c := range safe[start:end] {
			batchIDs = append(batchIDs, c.ID)
		}
		filter := buildAutoInSafeDeleteFilter(batchIDs)
		var batchDeleted int64

		_, txErr := session.WithTransaction(ctx, func(txCtx mongo.SessionContext) (interface{}, error) {
			batchDeleted = 0
			res, delErr := svcCtx.InboundReceiptModel.DeleteMany(txCtx, filter)
			if delErr != nil {
				return nil, delErr
			}
			if res.DeletedCount != int64(len(batchIDs)) {
				return nil, fmt.Errorf(
					"批次[%d:%d]条件删除条数不匹配（期望 %d，实际 %d）：可能存在并发修改或字段异常，已自动回滚本批",
					start, end, len(batchIDs), res.DeletedCount,
				)
			}
			batchDeleted = res.DeletedCount
			return nil, nil
		}, pruneTransactionOptions())
		if txErr != nil {
			return deleted, batchesCommitted, fmt.Errorf("事务删除批次[%d:%d]失败: %w", start, end, txErr)
		}
		deleted += batchDeleted
		batchesCommitted++
	}
	return deleted, batchesCommitted, nil
}

// RollbackPrunedAutoInReceipts 从指定归档集合预览（默认 dry-run）或分批事务无损恢复历史 AUTO_IN_ 入库单。
func RollbackPrunedAutoInReceipts(ctx context.Context, svcCtx *svc.ServiceContext, opts AutoInRollbackOptions) (*AutoInRollbackReport, error) {
	if svcCtx == nil || svcCtx.DBClient == nil || svcCtx.InboundReceiptModel == nil {
		return nil, errors.New("MongoDB 客户端或 inbound_receipt 集合未初始化")
	}
	archiveName := strings.TrimSpace(opts.ArchiveCollection)
	if err := ValidateAutoInArchiveCollectionName(archiveName); err != nil {
		return nil, err
	}
	batchSize, err := ValidateAutoInPruneBatchSize(opts.BatchSize)
	if err != nil {
		return nil, err
	}

	mode := "dry-run"
	if opts.Apply {
		mode = "apply"
	}
	report := &AutoInRollbackReport{
		Mode:              mode,
		ExecutedAt:        time.Now().In(autoInPruneBeijingZone).Format(time.RFC3339),
		ArchiveCollection: archiveName,
		BatchSize:         batchSize,
		ConflictDetails:   make([]string, 0),
	}

	archiveCol := svcCtx.InboundReceiptModel.Database().Collection(archiveName)
	cur, err := archiveCol.Find(ctx, bson.M{}, options.Find().SetSort(bson.D{{Key: "_id", Value: 1}}))
	if err != nil {
		return nil, fmt.Errorf("读取归档集合 %s 失败: %w", archiveName, err)
	}
	defer cur.Close(ctx)

	type restoreItem struct {
		ID       primitive.ObjectID
		Code     string
		RawDoc   bson.D
		RawBytes []byte
	}
	items := make([]restoreItem, 0)
	for cur.Next(ctx) {
		var env autoInArchiveRawEnvelope
		if err = cur.Decode(&env); err != nil {
			return nil, fmt.Errorf("解析归档记录失败: %w", err)
		}
		if env.SourceCollection != autoInSourceCollectionName {
			report.ConflictDetails = append(report.ConflictDetails, fmt.Sprintf("id=%s source_collection 非 inbound_receipt (%q)", env.ID.Hex(), env.SourceCollection))
			continue
		}
		if len(env.OriginalDoc) == 0 {
			report.ConflictDetails = append(report.ConflictDetails, fmt.Sprintf("id=%s 缺少 original_doc", env.ID.Hex()))
			continue
		}
		var rawDoc bson.D
		if err = bson.Unmarshal(env.OriginalDoc, &rawDoc); err != nil {
			return nil, fmt.Errorf("解析归档 original_doc[%s] 失败: %w", env.ID.Hex(), err)
		}
		var receipt model.InboundReceipt
		if err = bson.Unmarshal(env.OriginalDoc, &receipt); err != nil {
			return nil, fmt.Errorf("解析归档入库单结构体[%s] 失败: %w", env.ID.Hex(), err)
		}
		if receipt.Id != env.ID {
			report.ConflictDetails = append(report.ConflictDetails, fmt.Sprintf("id=%s 与 original_doc._id=%s 不一致", env.ID.Hex(), receipt.Id.Hex()))
			continue
		}
		if !code.IsAutoInboundCode(receipt.Code) {
			report.ConflictDetails = append(report.ConflictDetails, fmt.Sprintf("id=%s 单号[%s]非 AUTO_IN_ 前缀", env.ID.Hex(), receipt.Code))
			continue
		}
		items = append(items, restoreItem{
			ID:       receipt.Id,
			Code:     receipt.Code,
			RawDoc:   rawDoc,
			RawBytes: append([]byte(nil), env.OriginalDoc...),
		})
	}
	if err = cur.Err(); err != nil {
		return nil, err
	}
	report.ArchiveTotal = int64(len(items) + len(report.ConflictDetails))

	// 检查 inbound_receipt 中已存在的 _id 与 code，区分幂等已存在 vs 冲突
	existingByID := make(map[primitive.ObjectID]string)
	existingByCode := make(map[string]primitive.ObjectID)
	for start := 0; start < len(items); start += autoInQueryChunkSize {
		end := start + autoInQueryChunkSize
		if end > len(items) {
			end = len(items)
		}
		ids := make([]primitive.ObjectID, 0, end-start)
		codes := make([]string, 0, end-start)
		for _, it := range items[start:end] {
			ids = append(ids, it.ID)
			codes = append(codes, it.Code)
		}
		fCur, fErr := svcCtx.InboundReceiptModel.Find(
			ctx,
			bson.M{"$or": bson.A{
				bson.M{"_id": bson.M{"$in": ids}},
				bson.M{"code": bson.M{"$in": codes}},
			}},
			options.Find().SetProjection(bson.M{"_id": 1, "code": 1}),
		)
		if fErr != nil {
			return nil, fmt.Errorf("核查 inbound_receipt 现有记录失败: %w", fErr)
		}
		for fCur.Next(ctx) {
			var row struct {
				ID   primitive.ObjectID `bson:"_id"`
				Code string             `bson:"code"`
			}
			if decErr := fCur.Decode(&row); decErr != nil {
				_ = fCur.Close(ctx)
				return nil, decErr
			}
			existingByID[row.ID] = row.Code
			existingByCode[row.Code] = row.ID
		}
		if fErr = fCur.Err(); fErr != nil {
			_ = fCur.Close(ctx)
			return nil, fErr
		}
		_ = fCur.Close(ctx)
	}

	toRestore := make([]restoreItem, 0, len(items))
	for _, it := range items {
		if existingCode, ok := existingByID[it.ID]; ok {
			if existingCode == it.Code {
				report.AlreadyPresent++
				continue
			}
			report.ConflictDetails = append(report.ConflictDetails, fmt.Sprintf("id=%s 已存在但单号不同（现库=%s，归档=%s）", it.ID.Hex(), existingCode, it.Code))
			continue
		}
		if existingID, ok := existingByCode[it.Code]; ok && existingID != it.ID {
			report.ConflictDetails = append(report.ConflictDetails, fmt.Sprintf("code=%s 已被其他记录占用（现库 id=%s，归档 id=%s）", it.Code, existingID.Hex(), it.ID.Hex()))
			continue
		}
		toRestore = append(toRestore, it)
	}
	report.ToRestoreCount = int64(len(toRestore))
	report.ConflictCount = int64(len(report.ConflictDetails))

	if !opts.Apply {
		return report, nil
	}
	if report.ConflictCount > 0 {
		return report, fmt.Errorf("归档恢复检测到 %d 条冲突，已中止回写", report.ConflictCount)
	}
	if len(toRestore) == 0 {
		return report, nil
	}

	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		return nil, fmt.Errorf("开启恢复事务会话失败: %w", err)
	}
	defer session.EndSession(ctx)

	for start := 0; start < len(toRestore); start += batchSize {
		end := start + batchSize
		if end > len(toRestore) {
			end = len(toRestore)
		}
		docs := make([]interface{}, 0, end-start)
		for _, it := range toRestore[start:end] {
			docs = append(docs, it.RawDoc)
		}
		var batchInserted int64
		_, txErr := session.WithTransaction(ctx, func(txCtx mongo.SessionContext) (interface{}, error) {
			batchInserted = 0
			res, insErr := svcCtx.InboundReceiptModel.InsertMany(txCtx, docs)
			if insErr != nil {
				return nil, insErr
			}
			if len(res.InsertedIDs) != len(docs) {
				return nil, fmt.Errorf("恢复批次[%d:%d]写入条数不匹配：期望 %d，实际 %d", start, end, len(docs), len(res.InsertedIDs))
			}
			batchInserted = int64(len(res.InsertedIDs))
			return nil, nil
		}, pruneTransactionOptions())
		if txErr != nil {
			return report, fmt.Errorf("恢复批次[%d:%d]事务失败: %w", start, end, txErr)
		}
		report.RestoredCount += batchInserted
		report.BatchesCommitted++
	}
	return report, nil
}

func chunkStrings(items []string, size int) [][]string {
	if len(items) == 0 || size <= 0 {
		return nil
	}
	chunks := make([][]string, 0, (len(items)+size-1)/size)
	for start := 0; start < len(items); start += size {
		end := start + size
		if end > len(items) {
			end = len(items)
		}
		chunks = append(chunks, items[start:end])
	}
	return chunks
}

func sliceStrings(items []string, start, size int) []string {
	if start >= len(items) || size <= 0 {
		return nil
	}
	end := start + size
	if end > len(items) {
		end = len(items)
	}
	return items[start:end]
}

func dedupeAndSortStrings(items []string) []string {
	seen := make(map[string]struct{}, len(items))
	out := make([]string, 0, len(items))
	for _, s := range items {
		if _, ok := seen[s]; ok {
			continue
		}
		seen[s] = struct{}{}
		out = append(out, s)
	}
	sort.Strings(out)
	return out
}
