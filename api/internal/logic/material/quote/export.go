package quote

import (
	"bytes"
	"context"
	"encoding/csv"
	"fmt"
	"net/http"
	"sort"
	"strconv"
	"strings"
	"time"

	"api/internal/types"
	"api/model"
	quoteCode "api/pkg/code"

	"github.com/shopspring/decimal"
	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

func (l *quoteService) export(req *types.MaterialQuoteIdRequest) (fileName string, body []byte, resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)
	quoteResp := new(types.MaterialQuoteResponse)
	quote, ok := findQuoteById(l.ctx, l.svcCtx, req.Id, quoteResp)
	if !ok {
		resp.Code = quoteResp.Code
		resp.Msg = quoteResp.Msg
		return "", nil, resp, nil
	}
	if msg, e := l.validateQuoteActive(quote); e != nil {
		logx.WithContext(l.ctx).Errorf("校验物料报价单[%s]来源首次交付记录失败: %v", req.Id, e)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return "", nil, resp, nil
	} else if msg != "" {
		resp.Code = http.StatusBadRequest
		resp.Msg = msg
		return "", nil, resp, nil
	}

	var buf bytes.Buffer
	buf.Write([]byte{0xEF, 0xBB, 0xBF})
	writer := csv.NewWriter(&buf)
	rows := [][]string{
		{"报价单号", quote.QuoteNo},
		{"客户", quote.CustomerName},
		{"物料", quote.MaterialName},
		{"型号", quote.MaterialModel},
		{"规格", quote.MaterialSpecification},
		{"单位", quote.MaterialUnit},
		{"来源出库单", quote.SourceOrderCode},
		{"报价方式", quote.QuoteMode},
		{"最终报价单价", fmt.Sprintf("%.4f", quote.FinalPrice)},
		{"备注", quote.Remark},
		{},
	}
	for _, row := range rows {
		if err = writer.Write(sanitizeQuoteCSVRow(row)); err != nil {
			return "", nil, nil, err
		}
	}

	if quote.QuoteMode == quoteCode.QuoteModeDetailed {
		if err = writer.Write([]string{"类型", "序号", "成本项", "是否启用", "金额", "备注"}); err != nil {
			return "", nil, nil, err
		}
		costItems := append([]model.MaterialQuoteCostItem(nil), quote.CostItems...)
		sortModelCostItems(costItems)
		for _, item := range costItems {
			if err = writer.Write(sanitizeQuoteCSVRow([]string{
				item.CategoryName,
				fmt.Sprintf("%d", item.Index),
				item.Name,
				boolText(item.Enabled),
				fmt.Sprintf("%.4f", item.Amount),
				item.Remark,
			})); err != nil {
				return "", nil, nil, err
			}
		}
	} else {
		if err = writer.Write([]string{"简单报价单价", fmt.Sprintf("%.4f", quote.SimplePrice)}); err != nil {
			return "", nil, nil, err
		}
	}
	writer.Flush()
	if err = writer.Error(); err != nil {
		return "", nil, nil, err
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return quote.QuoteNo + ".csv", buf.Bytes(), resp, nil
}

func sanitizeQuoteCSVCell(cell string) string {
	if cell == "" {
		return cell
	}
	trimmed := strings.TrimLeft(cell, " ")
	if trimmed == "" {
		return cell
	}
	switch trimmed[0] {
	case '=', '+', '@', '\t', '\r':
		return "'" + cell
	case '-':
		if _, err := strconv.ParseFloat(strings.TrimSpace(cell), 64); err != nil {
			return "'" + cell
		}
	}
	return cell
}

func sanitizeQuoteCSVRow(row []string) []string {
	out := make([]string, len(row))
	for i, cell := range row {
		out[i] = sanitizeQuoteCSVCell(cell)
	}
	return out
}

func toTypeQuote(one model.MaterialQuote) types.MaterialQuote {
	return types.MaterialQuote{
		Id:                    one.Id.Hex(),
		QuoteNo:               one.QuoteNo,
		CustomerId:            one.CustomerId,
		CustomerName:          one.CustomerName,
		MaterialId:            one.MaterialId,
		MaterialName:          one.MaterialName,
		MaterialModel:         one.MaterialModel,
		MaterialSpecification: one.MaterialSpecification,
		MaterialUnit:          one.MaterialUnit,
		DeliveryId:            one.DeliveryId,
		SourceOrderCode:       one.SourceOrderCode,
		QuoteMode:             one.QuoteMode,
		Status:                one.Status,
		Currency:              one.Currency,
		CostItems:             toTypeCostItems(one.CostItems),
		SimplePrice:           one.SimplePrice,
		TotalCost:             one.TotalCost,
		ProfitRate:            profitRateFromAmounts(one.TotalCost, one.ProfitAmount),
		ProfitAmount:          one.ProfitAmount,
		TaxRate:               one.TaxRate,
		TaxAmount:             one.TaxAmount,
		FinalPrice:            one.FinalPrice,
		TotalAmount:           one.TotalAmount,
		ValidFrom:             one.ValidFrom,
		ValidTo:               one.ValidTo,
		Remark:                one.Remark,
		SourceValid:           one.SourceValid || strings.TrimSpace(one.SourceInvalidReason) == "",
		SourceInvalidReason:   one.SourceInvalidReason,
		CreatorId:             one.CreatorId,
		CreatorName:           one.CreatorName,
		CreatedAt:             one.CreatedAt,
		UpdatedAt:             one.UpdatedAt,
	}
}

func toTypeCostItems(input []model.MaterialQuoteCostItem) []types.MaterialQuoteCostItem {
	items := append([]model.MaterialQuoteCostItem(nil), input...)
	sortModelCostItems(items)
	result := make([]types.MaterialQuoteCostItem, 0, len(items))
	for _, one := range items {
		result = append(result, types.MaterialQuoteCostItem{
			Index:        one.Index,
			CategoryCode: one.CategoryCode,
			CategoryName: one.CategoryName,
			Name:         one.Name,
			Enabled:      one.Enabled,
			Custom:       one.Custom,
			Amount:       one.Amount,
			Remark:       one.Remark,
		})
	}
	return result
}

func sortModelCostItems(items []model.MaterialQuoteCostItem) {
	sort.SliceStable(items, func(i, j int) bool {
		left, right := categoryRank(items[i].CategoryCode), categoryRank(items[j].CategoryCode)
		if left != right {
			return left < right
		}
		if items[i].Index != items[j].Index {
			return items[i].Index < items[j].Index
		}
		return items[i].Name < items[j].Name
	})
}

func categoryRank(code string) int {
	switch strings.TrimSpace(code) {
	case "material":
		return 10
	case "process":
		return 20
	case "labor_equipment":
		return 30
	case "quality":
		return 40
	case "packing", "freight", "packing_logistics":
		return 50
	case "management":
		return 70
	case "tooling":
		return 80
	case "loss":
		return 90
	case "other":
		return 110
	default:
		return 999
	}
}

func categoryName(code string) string {
	switch strings.TrimSpace(code) {
	case "material":
		return "材料成本"
	case "process":
		return "加工工序成本"
	case "labor_equipment":
		return "人工/设备成本"
	case "quality":
		return "质量成本"
	case "packing", "freight", "packing_logistics":
		return "包装/物流成本"
	case "management":
		return "管理成本"
	case "tooling":
		return "模具/治具摊销"
	case "loss":
		return "损耗成本"
	default:
		return "其他成本"
	}
}

func quoteCurrency(currency string) string {
	currency = strings.TrimSpace(currency)
	if currency == "" {
		return "CNY"
	}
	return currency
}

func newQuoteNo() string {
	objectId := primitive.NewObjectID().Hex()
	return "MQ-" + time.Now().Format("20060102150405") + "-" + objectId[len(objectId)-6:]
}

func contextString(ctx context.Context, key string) string {
	value, ok := ctx.Value(key).(string)
	if !ok {
		return ""
	}
	return value
}

func roundMoney(value float64) float64 {
	return decimal.NewFromFloat(value).Round(4).InexactFloat64()
}

func roundRate(value float64) float64 {
	return decimal.NewFromFloat(value).Round(5).InexactFloat64()
}

func profitRateFromAmounts(totalCost float64, profitAmount float64) float64 {
	profitBase := decimal.NewFromFloat(totalCost).Add(decimal.NewFromFloat(profitAmount))
	if !profitBase.GreaterThan(decimal.Zero) {
		return 0
	}
	return roundRate(decimal.NewFromFloat(profitAmount).Div(profitBase).InexactFloat64())
}

func boolText(value bool) string {
	if value {
		return "是"
	}
	return "否"
}
