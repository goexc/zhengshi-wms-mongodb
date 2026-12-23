// Package attachmentx preserves the existing images/ relative-reference contract.
package attachmentx

import (
	"bytes"
	"crypto/rand"
	"encoding/hex"
	"fmt"
	"path"
	"strings"
	"time"
)

const MaxFiles = 10
const MaxFileBytes int64 = 20 << 20
const MaxRequestBytes int64 = MaxFileBytes + (1 << 20)

func Prefix(scope string) (string, error) {
	switch scope {
	case "":
		return "", nil
	case "acceptance":
		return "acceptance/", nil
	case "acceptance_redemption":
		return "acceptance/redemption/", nil
	case "invoice":
		return "invoice/", nil
	case "supplier_invoice":
		return "supplier_invoice/", nil
	case "outbound_receipt":
		return "outbound/receipt/", nil
	case "inbound_receipt":
		return "inbound/receipt/", nil
	default:
		return "", fmt.Errorf("不支持的附件业务分类")
	}
}

func Scope(reference string) string {
	switch {
	case strings.HasPrefix(reference, "acceptance/redemption/"):
		return "acceptance_redemption"
	case strings.HasPrefix(reference, "acceptance/"):
		return "acceptance"
	case strings.HasPrefix(reference, "invoice/"):
		return "invoice"
	case strings.HasPrefix(reference, "supplier_invoice/"):
		return "supplier_invoice"
	case strings.HasPrefix(reference, "outbound/receipt/"):
		return "outbound_receipt"
	case strings.HasPrefix(reference, "inbound/receipt/"):
		return "inbound_receipt"
	default:
		return ""
	}
}

func ValidateReference(reference string) error {
	if reference == "" || strings.TrimSpace(reference) != reference || len(reference) > 512 || strings.HasPrefix(reference, "/") || strings.HasPrefix(reference, "images/") || strings.ContainsAny(reference, "\\,:?#%\x00\r\n") {
		return fmt.Errorf("附件引用格式错误")
	}
	for _, part := range strings.Split(reference, "/") {
		if part == "" || part == "." || part == ".." {
			return fmt.Errorf("附件引用格式错误")
		}
	}
	return nil
}

func ValidateReferences(references []string) ([]string, error) {
	if len(references) > MaxFiles {
		return nil, fmt.Errorf("每组附件最多%d个", MaxFiles)
	}
	result := make([]string, 0, len(references))
	seen := make(map[string]bool)
	for _, reference := range references {
		if err := ValidateReference(reference); err != nil {
			return nil, err
		}
		if !seen[reference] {
			result = append(result, reference)
			seen[reference] = true
		}
	}
	return result, nil
}

// ValidateScopedReferences allows the legacy flat/unspecified directory contract
// while preventing new financial files from being attached under the wrong use.
// Existing references may be retained without moving or rewriting old records.
func ValidateScopedReferences(references []string, expectedScope string, existing []string) error {
	if _, err := Prefix(expectedScope); err != nil || expectedScope == "" {
		return fmt.Errorf("附件业务分类不合法")
	}
	clean, err := ValidateReferences(references)
	if err != nil {
		return err
	}
	previous := make(map[string]bool, len(existing))
	for _, reference := range existing {
		previous[reference] = true
	}
	for _, reference := range clean {
		if actual := Scope(reference); actual != "" && actual != expectedScope && !previous[reference] {
			return fmt.Errorf("附件用途与当前单据不一致，请在对应附件区域上传")
		}
	}
	return nil
}

func NewReference(scope, filename string, now time.Time) (string, error) {
	prefix, err := Prefix(scope)
	if err != nil {
		return "", err
	}
	ext := strings.ToLower(path.Ext(strings.ReplaceAll(filename, "\\", "/")))
	if !isAllowedUploadExt(ext) {
		return "", fmt.Errorf("支持图片、PDF、OFD、Word和Excel文件")
	}
	if scope != "" {
		prefix += now.Format("2006/01/")
	}
	var id [16]byte
	if _, err := rand.Read(id[:]); err != nil {
		return "", err
	}
	return prefix + hex.EncodeToString(id[:]) + ext, nil
}

func isAllowedUploadExt(ext string) bool {
	switch ext {
	case ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".pdf", ".ofd", ".doc", ".docx", ".xls", ".xlsx":
		return true
	default:
		return false
	}
}

// InspectUploadContent validates file magic bytes against the allowed extension and returns
// explicit safe Content-Type and Content-Disposition headers for object storage.
func InspectUploadContent(filename string, header []byte) (contentType string, disposition string, err error) {
	ext := strings.ToLower(path.Ext(strings.ReplaceAll(filename, "\\", "/")))
	if !isAllowedUploadExt(ext) {
		return "", "", fmt.Errorf("支持图片、PDF、OFD、Word和Excel文件")
	}
	if len(header) == 0 {
		return "", "", fmt.Errorf("文件内容不能为空")
	}
	switch ext {
	case ".jpg", ".jpeg":
		if len(header) >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF {
			return "image/jpeg", "", nil
		}
	case ".png":
		if len(header) >= 8 && bytes.Equal(header[:8], []byte{0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A}) {
			return "image/png", "", nil
		}
	case ".gif":
		if len(header) >= 6 && (bytes.HasPrefix(header, []byte("GIF87a")) || bytes.HasPrefix(header, []byte("GIF89a"))) {
			return "image/gif", "", nil
		}
	case ".webp":
		if len(header) >= 12 && bytes.HasPrefix(header, []byte("RIFF")) && bytes.Equal(header[8:12], []byte("WEBP")) {
			return "image/webp", "", nil
		}
	case ".bmp":
		if len(header) >= 2 && header[0] == 'B' && header[1] == 'M' {
			return "image/bmp", "", nil
		}
	case ".pdf":
		trimmed := bytes.TrimLeft(header, "\xEF\xBB\xBF \t\r\n")
		if bytes.HasPrefix(trimmed, []byte("%PDF-")) {
			return "application/pdf", "", nil
		}
	case ".ofd":
		if isZIPHeader(header) {
			return "application/octet-stream", "attachment", nil
		}
	case ".docx":
		if isZIPHeader(header) {
			return "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "attachment", nil
		}
	case ".xlsx":
		if isZIPHeader(header) {
			return "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "attachment", nil
		}
	case ".doc":
		if isOLE2Header(header) {
			return "application/msword", "attachment", nil
		}
	case ".xls":
		if isOLE2Header(header) {
			return "application/vnd.ms-excel", "attachment", nil
		}
	}
	return "", "", fmt.Errorf("文件内容与扩展名不匹配或格式不受支持")
}

func isZIPHeader(b []byte) bool {
	return len(b) >= 4 && b[0] == 'P' && b[1] == 'K' &&
		((b[2] == 0x03 && b[3] == 0x04) || (b[2] == 0x05 && b[3] == 0x06) || (b[2] == 0x07 && b[3] == 0x08))
}

func isOLE2Header(b []byte) bool {
	return len(b) >= 8 && bytes.Equal(b[:8], []byte{0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1})
}
