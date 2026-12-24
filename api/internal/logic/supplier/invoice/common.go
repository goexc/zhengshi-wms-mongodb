package invoice

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"api/pkg/attachmentx"
	"api/pkg/code"
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"math"
	"net/http"
	"strings"
	"time"
	"unicode/utf8"

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readconcern"
	"go.mongodb.org/mongo-driver/mongo/writeconcern"
)

const maxSupplierMoney = 9999999999.99

var beijingZone = time.FixedZone("CST", 8*3600)

type ruleError struct {
	code    int
	message string
}

func (e *ruleError) Error() string  { return e.message }
func invalid(message string) error  { return &ruleError{http.StatusBadRequest, message} }
func conflict(message string) error { return &ruleError{http.StatusConflict, message} }

func responseStatus(ctx context.Context, err error) (int, string) {
	if err == nil {
		return http.StatusOK, "成功"
	}
	var rule *ruleError
	if errors.As(err, &rule) {
		return rule.code, rule.message
	}
	if errors.Is(err, mongo.ErrNoDocuments) {
		return http.StatusNotFound, "记录不存在"
	}
	if mongo.IsDuplicateKeyError(err) {
		return http.StatusConflict, "发票号码或请求已存在，请刷新核对"
	}
	logx.WithContext(ctx).Errorf("supplier invoice operation: %v", err)
	return http.StatusInternalServerError, "操作失败或结果尚未确认，请保留当前请求并重试或刷新核对"
}

func parseOID(value string) (primitive.ObjectID, error) {
	id, err := primitive.ObjectIDFromHex(strings.TrimSpace(value))
	if err != nil || id.IsZero() {
		return id, invalid("记录或供应商ID格式错误")
	}
	return id, nil
}

func moneyMinor(value float64, allowZero bool) (int64, error) {
	if math.IsNaN(value) || math.IsInf(value, 0) || value < 0 || value > maxSupplierMoney || (!allowZero && value == 0) {
		return 0, invalid("金额须在允许范围内且大于0（税额可为0）")
	}
	d := decimal.NewFromFloat(value).Shift(2)
	if !d.Equal(d.Truncate(0)) {
		return 0, invalid("金额最多保留两位小数")
	}
	return d.IntPart(), nil
}

func major(minor int64) float64 {
	return code.MinorToMoney(minor)
}

func hashJSON(v any) string {
	b, _ := json.Marshal(v)
	sum := sha256.Sum256(b)
	return hex.EncodeToString(sum[:])
}

func invoiceNumberKey(value string) (string, string, error) {
	value = strings.TrimSpace(value)
	if value == "" || utf8.RuneCountInString(value) > 128 {
		return "", "", invalid("发票号码必填且最多128字")
	}
	for _, r := range value {
		if r < ' ' {
			return "", "", invalid("发票号码不能含控制字符")
		}
	}
	return value, hashJSON(strings.ToUpper(value)), nil
}

func validDate(value int64, allowZero bool) bool {
	if value == 0 {
		return allowZero
	}
	if value < 0 {
		return false
	}
	year := time.Unix(value, 0).In(beijingZone).Year()
	return year >= 1970 && year <= 2100
}

func annexString(values []string) (string, error) {
	clean, err := attachmentx.ValidateReferences(values)
	if err != nil {
		return "", invalid(err.Error())
	}
	return strings.Join(clean, ","), nil
}

func annexList(raw string) []string {
	if strings.TrimSpace(raw) == "" {
		return []string{}
	}
	parts := strings.Split(raw, ",")
	out := make([]string, 0, len(parts))
	for _, p := range parts {
		if s := strings.TrimSpace(p); s != "" {
			out = append(out, s)
		}
	}
	return out
}

func cleanRemark(value string) (string, error) {
	value = strings.TrimSpace(value)
	if utf8.RuneCountInString(value) > 500 {
		return "", invalid("备注最多500字")
	}
	return value, nil
}

func actor(ctx context.Context) (string, string) {
	uid, _ := ctx.Value("uid").(string)
	name, _ := ctx.Value("name").(string)
	return uid, name
}

func makeHistory(ctx context.Context, action, note, reqKey, reqHash string) model.DocumentHistory {
	uid, uname := actor(ctx)
	return model.DocumentHistory{
		Action:         action,
		Remark:         note,
		Time:           time.Now().Unix(),
		Operator:       uid,
		OperatorName:   uname,
		IdempotencyKey: reqKey,
		RequestHash:    reqHash,
	}
}

func replayHistory(events []model.DocumentHistory, reqKey, reqHash string) (bool, error) {
	for _, ev := range events {
		if ev.IdempotencyKey == reqKey {
			if ev.RequestHash != reqHash {
				return false, conflict("幂等键已用于不同操作内容")
			}
			return true, nil
		}
	}
	return false, nil
}

func mergeRefs(old []string, values ...string) []string {
	result := append([]string{}, old...)
	seen := make(map[string]bool, len(old))
	for _, v := range old {
		seen[v] = true
	}
	for _, val := range values {
		for _, v := range annexList(val) {
			if !seen[v] {
				result = append(result, v)
				seen[v] = true
			}
		}
	}
	return result
}

func bindAttachments(ctx context.Context, s *svc.ServiceContext, refs []string, scope string, old []string) error {
	if err := attachmentx.ValidateScopedReferences(refs, scope, old); err != nil {
		return invalid(err.Error())
	}
	for _, ref := range refs {
		if s.ImageModel == nil {
			return invalid("附件元数据服务不可用")
		}
		res, err := s.ImageModel.UpdateOne(ctx, bson.M{"object_key": ref, "deleting": bson.M{"$ne": true}}, bson.M{"$inc": bson.M{"reference_revision": int64(1)}})
		if err != nil {
			return err
		}
		if res.MatchedCount != 1 {
			if err = s.ImageModel.FindOne(ctx, bson.M{"object_key": ref}).Err(); err == nil {
				return invalid("附件正在删除，请重新上传")
			}
			if !errors.Is(err, mongo.ErrNoDocuments) {
				return err
			}
			found := false
			for _, v := range old {
				if v == ref {
					found = true
					break
				}
			}
			if !found {
				return invalid("附件不存在或已删除，请重新上传")
			}
		}
	}
	return nil
}

func runTx(ctx context.Context, s *svc.ServiceContext, fn func(mongo.SessionContext) error) error {
	session, err := s.DBClient.StartSession()
	if err != nil {
		return err
	}
	defer session.EndSession(ctx)
	opts := options.Transaction().SetReadConcern(readconcern.Snapshot()).SetWriteConcern(writeconcern.Majority())
	_, err = session.WithTransaction(ctx, func(sc mongo.SessionContext) (interface{}, error) {
		return nil, fn(sc)
	}, opts)
	return err
}

func touchSupplier(ctx context.Context, s *svc.ServiceContext, supplierID string) (model.Supplier, error) {
	var supplier model.Supplier
	id, err := parseOID(supplierID)
	if err != nil {
		return supplier, err
	}
	err = s.SupplierModel.FindOneAndUpdate(
		ctx,
		bson.M{"_id": id, "status": bson.M{"$ne": "删除"}},
		bson.M{"$inc": bson.M{"document_revision": int64(1)}},
		options.FindOneAndUpdate().SetReturnDocument(options.After),
	).Decode(&supplier)
	if errors.Is(err, mongo.ErrNoDocuments) {
		return supplier, invalid("供应商不存在或已删除")
	}
	return supplier, err
}

func viewSupplierInvoice(row model.SupplierInvoice) types.SupplierInvoice {
	hist := make([]types.CustomerDocumentHistory, 0, len(row.History))
	for _, h := range row.History {
		hist = append(hist, types.CustomerDocumentHistory{
			Action: h.Action, Remark: h.Remark, Time: h.Time, Operator: h.Operator, OperatorName: h.OperatorName,
		})
	}
	codes := row.RelatedCodes
	if codes == nil {
		codes = []string{}
	}
	return types.SupplierInvoice{
		Id: row.Id.Hex(), SupplierId: row.SupplierId, SupplierName: row.SupplierName,
		OperatingEntityId: row.OperatingEntityId, OperatingEntityName: row.OperatingEntityName, OperatingEntityShortName: row.OperatingEntityShortName,
		InvoiceNumber: row.InvoiceNumber, InvoiceDate: row.InvoiceDate, TaxRate: row.TaxRate,
		AmountExcludingTax: row.AmountExcludingTax, TaxAmount: row.TaxAmount, TotalAmount: row.TotalAmount,
		Annex: annexList(row.Annex), RelatedCodes: codes, Remark: row.Remark, Status: row.Status,
		Version: row.Version, CreatedAt: row.CreatedAt, UpdatedAt: row.UpdatedAt, CreatorName: row.CreatorName,
		History: hist,
	}
}

func prepareSupplierInvoice(req *types.SupplierInvoiceSaveRequest) (model.SupplierInvoice, error) {
	var row model.SupplierInvoice
	id, err := parseOID(req.SupplierId)
	if err != nil {
		return row, err
	}
	row.SupplierId = id.Hex()
	if eid := strings.TrimSpace(req.OperatingEntityId); eid != "" {
		eoid, eErr := parseOID(eid)
		if eErr != nil {
			return row, invalid("我方交易主体 ID 格式错误")
		}
		row.OperatingEntityId = eoid.Hex()
	}
	row.InvoiceNumber, row.NumberKey, err = invoiceNumberKey(req.InvoiceNumber)
	if err != nil {
		return row, err
	}
	if !validDate(req.InvoiceDate, false) {
		return row, invalid("开票日期不合法")
	}
	row.InvoiceDate = req.InvoiceDate
	if math.IsNaN(req.TaxRate) || math.IsInf(req.TaxRate, 0) || req.TaxRate < 0 || req.TaxRate > 100 {
		return row, invalid("税率须在0到100之间，例如13表示13%")
	}
	row.TaxRate = req.TaxRate
	row.AmountExcludingTaxMinor, err = moneyMinor(req.AmountExcludingTax, false)
	if err != nil {
		return row, err
	}
	row.TaxAmountMinor, err = moneyMinor(req.TaxAmount, true)
	if err != nil {
		return row, err
	}
	row.TotalAmountMinor, err = moneyMinor(req.TotalAmount, false)
	if err != nil {
		return row, err
	}
	if row.AmountExcludingTaxMinor+row.TaxAmountMinor != row.TotalAmountMinor {
		return row, invalid("未税金额加税额必须等于价税合计")
	}
	row.AmountExcludingTax = major(row.AmountExcludingTaxMinor)
	row.TaxAmount = major(row.TaxAmountMinor)
	row.TotalAmount = major(row.TotalAmountMinor)
	row.Annex, err = annexString(req.Annex)
	if err != nil {
		return row, err
	}
	row.Remark, err = cleanRemark(req.Remark)
	if err != nil {
		return row, err
	}
	row.RelatedCodes = code.NormalizeRelatedCodes(req.RelatedCodes)
	return row, nil
}

func saveSupplierInvoice(ctx context.Context, s *svc.ServiceContext, req *types.SupplierInvoiceSaveRequest, create bool) *types.SupplierInvoiceResponse {
	resp := &types.SupplierInvoiceResponse{}
	prepared, err := prepareSupplierInvoice(req)
	if err != nil {
		resp.Code, resp.Msg = responseStatus(ctx, err)
		return resp
	}
	var result model.SupplierInvoice
	if create {
		if strings.TrimSpace(req.Id) != "" {
			resp.Code, resp.Msg = responseStatus(ctx, invalid("新增记录不能指定ID"))
			return resp
		}
		reqKey := strings.TrimSpace(req.IdempotencyKey)
		if reqKey == "" || len(reqKey) > 128 {
			resp.Code, resp.Msg = responseStatus(ctx, invalid("缺少有效幂等键，请重新打开表单"))
			return resp
		}
		reqHash := hashJSON(prepared)
		err = runTx(ctx, s, func(dbCtx mongo.SessionContext) error {
			var existing model.SupplierInvoice
			e := s.SupplierInvoiceModel.FindOne(dbCtx, bson.M{"idempotency_key": reqKey}).Decode(&existing)
			if e == nil {
				if existing.RequestHash != reqHash {
					return conflict("幂等键已用于不同登记内容")
				}
				result = existing
				return nil
			}
			if !errors.Is(e, mongo.ErrNoDocuments) {
				return e
			}
			supplier, e := touchSupplier(dbCtx, s, prepared.SupplierId)
			if e != nil {
				return e
			}
			entitySnap, entityStatus, entityMsg := svc.ResolveDocumentOperatingEntity(dbCtx, s, prepared.OperatingEntityId, supplier.OperatingEntityId, "", "", "", false)
			if entityStatus != 200 {
				return invalid(entityMsg)
			}
			if e = bindAttachments(dbCtx, s, annexList(prepared.Annex), "supplier_invoice", nil); e != nil {
				return e
			}
			uid, uname := actor(ctx)
			now := time.Now().Unix()
			result = prepared
			result.Id = primitive.NewObjectID()
			result.SupplierId = supplier.Id.Hex()
			result.SupplierName = supplier.Name
			result.OperatingEntityId = entitySnap.Id
			result.OperatingEntityName = entitySnap.Name
			result.OperatingEntityShortName = entitySnap.ShortName
			result.Status = "active"
			result.Version = 1
			result.IdempotencyKey = reqKey
			result.RequestHash = reqHash
			result.Creator = uid
			result.CreatorName = uname
			result.CreatedAt = now
			result.UpdatedAt = now
			result.History = []model.DocumentHistory{makeHistory(ctx, "create", "登记", reqKey, reqHash)}
			result.AttachmentHistory = mergeRefs(nil, result.Annex)
			_, e = s.SupplierInvoiceModel.InsertOne(dbCtx, result)
			return e
		})
		if mongo.IsDuplicateKeyError(err) {
			var existing model.SupplierInvoice
			if e := s.SupplierInvoiceModel.FindOne(ctx, bson.M{"idempotency_key": reqKey}).Decode(&existing); e == nil {
				if existing.RequestHash == reqHash {
					result = existing
					err = nil
				} else {
					err = conflict("幂等键已用于不同登记内容")
				}
			}
		}
	} else {
		id, e := parseOID(req.Id)
		if e != nil {
			resp.Code, resp.Msg = responseStatus(ctx, e)
			return resp
		}
		reqKey := fmt.Sprintf("update:%s:%d", id.Hex(), req.Version)
		reqHash := hashJSON([]any{"update", id.Hex(), req.Version, prepared})
		err = runTx(ctx, s, func(dbCtx mongo.SessionContext) error {
			var current model.SupplierInvoice
			if e := s.SupplierInvoiceModel.FindOne(dbCtx, bson.M{"_id": id}).Decode(&current); e != nil {
				return e
			}
			if repeated, e := replayHistory(current.History, reqKey, reqHash); e != nil {
				return e
			} else if repeated {
				result = current
				return nil
			}
			if current.Status != "active" {
				return conflict("已作废发票不能修改")
			}
			if req.Version < 1 || current.Version != req.Version {
				return conflict("记录已被修改，请刷新后重试")
			}
			supplier, e := touchSupplier(dbCtx, s, prepared.SupplierId)
			if e != nil {
				return e
			}
			if current.SupplierId != prepared.SupplierId {
				if _, e = touchSupplier(dbCtx, s, current.SupplierId); e != nil {
					return e
				}
			}
			entitySnap, entityStatus, entityMsg := svc.ResolveDocumentOperatingEntity(dbCtx, s, prepared.OperatingEntityId, supplier.OperatingEntityId, current.OperatingEntityId, current.OperatingEntityName, current.OperatingEntityShortName, current.SupplierId != prepared.SupplierId)
			if entityStatus != 200 {
				return invalid(entityMsg)
			}
			if e = bindAttachments(dbCtx, s, annexList(prepared.Annex), "supplier_invoice", mergeRefs(current.AttachmentHistory, current.Annex)); e != nil {
				return e
			}
			event := makeHistory(ctx, "update", "修改进项发票登记信息", reqKey, reqHash)
			bytes, _ := bson.Marshal(current)
			before := bson.M{}
			_ = bson.Unmarshal(bytes, &before)
			delete(before, "history")
			event.Before = before
			update := bson.M{
				"$set": bson.M{
					"supplier_id": supplier.Id.Hex(), "supplier_name": supplier.Name,
					"operating_entity_id": entitySnap.Id, "operating_entity_name": entitySnap.Name, "operating_entity_short_name": entitySnap.ShortName,
					"number_key": prepared.NumberKey, "invoice_number": prepared.InvoiceNumber,
					"invoice_date": prepared.InvoiceDate, "tax_rate": prepared.TaxRate,
					"amount_excluding_tax": prepared.AmountExcludingTax, "tax_amount": prepared.TaxAmount,
					"total_amount": prepared.TotalAmount,
					"amount_excluding_tax_minor": prepared.AmountExcludingTaxMinor,
					"tax_amount_minor": prepared.TaxAmountMinor, "total_amount_minor": prepared.TotalAmountMinor,
					"annex": prepared.Annex, "related_codes": prepared.RelatedCodes,
					"remark": prepared.Remark, "updated_at": event.Time,
				},
				"$inc":      bson.M{"version": 1},
				"$push":     bson.M{"history": event},
				"$addToSet": bson.M{"attachment_history": bson.M{"$each": annexList(prepared.Annex)}},
			}
			res, e := s.SupplierInvoiceModel.UpdateOne(dbCtx, bson.M{"_id": id, "version": req.Version, "status": "active"}, update)
			if e != nil {
				return e
			}
			if res.MatchedCount != 1 {
				return conflict("记录状态或版本已变化，请刷新后重试")
			}
			return s.SupplierInvoiceModel.FindOne(dbCtx, bson.M{"_id": id}).Decode(&result)
		})
	}
	resp.Code, resp.Msg = responseStatus(ctx, err)
	if err == nil {
		resp.Data = viewSupplierInvoice(result)
	}
	return resp
}
