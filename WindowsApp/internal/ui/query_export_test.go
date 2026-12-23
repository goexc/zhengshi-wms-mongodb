package ui

import (
	"context"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/xuri/excelize/v2"
	"zhengshi-wms-windowsapp/internal/api"
)

func TestWriteQueryExportIncludesMetadataAndRows(t *testing.T) {
	target := filepath.Join(t.TempDir(), "inbound.xlsx")
	queriedAt := time.Date(2026, 8, 21, 10, 30, 0, 0, time.Local)
	items := []api.InboundReceipt{{
		Code: "I-001", Type: "采购入库", Status: "审核通过", SupplierName: "测试供应商",
		TotalAmount: 100, Materials: []api.InboundMaterial{{EstimatedQuantity: 10, ActualQuantity: 8}},
	}}
	if err := writeQueryExportXLSXAtomic(
		context.Background(), target, "入库单查询结果", "入库类型=采购入库", "现有入库单查询接口",
		inboundExportColumns(), inboundExportRows(items), queriedAt,
	); err != nil {
		t.Fatal(err)
	}
	book, err := excelize.OpenFile(target)
	if err != nil {
		t.Fatal(err)
	}
	defer book.Close()
	for cell, want := range map[string]string{
		"A1": "入库单查询结果", "A2": "查询时间：2026-08-21 10:30:00", "A6": "入库单号", "A7": "I-001", "D7": "测试供应商",
	} {
		got, err := book.GetCellValue("查询结果", cell)
		if err != nil || got != want {
			t.Fatalf("%s=%q err=%v want=%q", cell, got, err, want)
		}
	}
	source, _ := book.GetCellValue("查询结果", "A4")
	if !strings.Contains(source, "未修改线上数据") {
		t.Fatalf("source note = %q", source)
	}
}

func TestWriteAtomicTargetDoesNotReplaceFileAfterCancellation(t *testing.T) {
	target := filepath.Join(t.TempDir(), "existing.xlsx")
	if err := os.WriteFile(target, []byte("existing"), 0o600); err != nil {
		t.Fatal(err)
	}
	ctx, cancel := context.WithCancel(context.Background())
	err := writeAtomicTarget(ctx, target, func(temporary string) error {
		if err := os.WriteFile(temporary, []byte("partial"), 0o600); err != nil {
			return err
		}
		cancel()
		return nil
	})
	if err == nil {
		t.Fatal("cancelled atomic write unexpectedly succeeded")
	}
	data, readErr := os.ReadFile(target)
	if readErr != nil || string(data) != "existing" {
		t.Fatalf("target=%q err=%v", data, readErr)
	}
	matches, globErr := filepath.Glob(filepath.Join(filepath.Dir(target), ".zhengshi-wms-*.partial"))
	if globErr != nil || len(matches) != 0 {
		t.Fatalf("partial files=%v err=%v", matches, globErr)
	}
}

func TestQueryExportRowsPreserveServerValues(t *testing.T) {
	inboundRows := inboundExportRows([]api.InboundReceipt{{
		Code: "I-1", FinanceStatus: "approved", TotalAmount: 150,
		Materials: []api.InboundMaterial{{Quantity: 2, EstimatedQuantity: 3, ActualQuantity: 2}}, Annex: []string{"a.png"},
	}})
	if len(inboundRows) != 1 || inboundRows[0][0] != "I-1" || inboundRows[0][7] != float64(2) || inboundRows[0][8] != "已核验" || inboundRows[0][9] != 150.0 {
		t.Fatalf("inbound rows = %#v", inboundRows)
	}
	hiddenInboundRows := inboundExportRowsWithPrice([]api.InboundReceipt{{
		Code: "I-1", FinanceStatus: "approved", TotalAmount: 150,
	}}, false)
	if len(hiddenInboundRows) != 1 || hiddenInboundRows[0][9] != "" {
		t.Fatalf("hidden inbound price rows = %#v", hiddenInboundRows)
	}
	outboundRows := outboundExportRows([]api.OutboundOrder{{Code: "O-1", Status: "已签收", FinanceStatus: "pending_review", DeliveryHasMark: true, TotalAmount: 99.5}})
	if len(outboundRows) != 1 || outboundRows[0][3] != "待核价 / 纸单涂改" || outboundRows[0][7] != 99.5 {
		t.Fatalf("outbound rows = %#v", outboundRows)
	}
	hiddenPriceRows := outboundExportRowsWithPrice([]api.OutboundOrder{{Code: "O-1", Status: "已签收", TotalAmount: 99.5}}, false)
	if len(hiddenPriceRows) != 1 || hiddenPriceRows[0][7] != "" {
		t.Fatalf("hidden price rows = %#v", hiddenPriceRows)
	}
}
