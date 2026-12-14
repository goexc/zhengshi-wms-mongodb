package ui

import (
	"context"
	"fmt"
	"os"
	"path/filepath"
	"runtime"
	"time"

	"github.com/xuri/excelize/v2"
	"golang.org/x/sys/windows"
)

// writeExcelizeWorkbookFile 将 excelize 工作簿直接流式写入目标文件并执行 fsync，
// 不依赖目标文件名的 .xlsx 后缀，兼容原子替换使用的 .partial 临时文件。
func writeExcelizeWorkbookFile(workbook *excelize.File, filePath string) error {
	file, err := os.OpenFile(filePath, os.O_WRONLY|os.O_CREATE|os.O_TRUNC, 0o644)
	if err != nil {
		return err
	}
	if err := workbook.Write(file); err != nil {
		_ = file.Close()
		return err
	}
	if err := file.Sync(); err != nil {
		_ = file.Close()
		return err
	}
	return file.Close()
}

func writeQueryExportXLSXAtomic(ctx context.Context, target, title, filters, source string, columns []queryExportColumn, rows [][]any, queriedAt time.Time) error {
	return writeAtomicTarget(ctx, target, func(temporary string) error {
		return writeQueryExportXLSX(temporary, title, filters, source, columns, rows, queriedAt)
	})
}

func writeFileAtomic(ctx context.Context, target string, data []byte, mode os.FileMode) error {
	return writeAtomicTarget(ctx, target, func(temporary string) error {
		return os.WriteFile(temporary, data, mode)
	})
}

func writeAtomicTarget(ctx context.Context, target string, write func(string) error) error {
	if err := ctx.Err(); err != nil {
		return err
	}
	directory := filepath.Dir(target)
	temporaryFile, err := os.CreateTemp(directory, ".zhengshi-wms-*.partial")
	if err != nil {
		return err
	}
	temporary := temporaryFile.Name()
	if closeErr := temporaryFile.Close(); closeErr != nil {
		_ = os.Remove(temporary)
		return closeErr
	}
	_ = os.Remove(temporary)
	defer os.Remove(temporary)
	if err := write(temporary); err != nil {
		return err
	}
	if err := ctx.Err(); err != nil {
		return err
	}
	from, err := windows.UTF16PtrFromString(temporary)
	if err != nil {
		return err
	}
	to, err := windows.UTF16PtrFromString(target)
	if err != nil {
		return err
	}
	if err := windows.MoveFileEx(from, to, windows.MOVEFILE_REPLACE_EXISTING|windows.MOVEFILE_WRITE_THROUGH); err != nil {
		return fmt.Errorf("提交导出文件失败: %w", err)
	}
	runtime.KeepAlive(from)
	runtime.KeepAlive(to)
	return nil
}
