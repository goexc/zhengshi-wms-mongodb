package app_version

import (
	"archive/zip"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"strconv"
	"strings"
	"unicode/utf16"
)

const (
	maxAndroidManifestBytes = 4 << 20 // 4 MiB guard against malformed zip entries
	maxAXMLStringCount      = 65535   // guard against string offset table amplification
	maxAXMLDecodedBytes     = 8 << 20 // 8 MiB cumulative unique decoded string budget

	resXMLType             uint16 = 0x0003
	resStringPoolType      uint16 = 0x0001
	resXMLResourceMapType  uint16 = 0x0180
	resXMLStartElementType uint16 = 0x0102

	stringPoolFlagUTF8 uint32 = 1 << 8

	attrTypeString uint8 = 0x03
	attrTypeIntDec uint8 = 0x10
	attrTypeIntHex uint8 = 0x11

	androidAttrVersionCode      uint32 = 0x0101021b
	androidAttrVersionName      uint32 = 0x0101021c
	androidAttrVersionCodeMajor uint32 = 0x01010576
)

// AndroidApkMeta holds key metadata parsed from an APK's binary AndroidManifest.xml.
type AndroidApkMeta struct {
	PackageName string
	VersionName string
	VersionCode int64
}

// ParseAndroidApkMeta opens an APK file on disk and extracts package, versionName, and versionCode
// from its binary AndroidManifest.xml without invoking external CLI tools.
func ParseAndroidApkMeta(apkPath string) (*AndroidApkMeta, error) {
	zr, err := zip.OpenReader(apkPath)
	if err != nil {
		return nil, errors.New("APK 压缩包结构损坏，请重新打包后上传")
	}
	defer zr.Close()

	var manifestFile *zip.File
	manifestCount := 0
	for _, f := range zr.File {
		if f.Name == "AndroidManifest.xml" {
			manifestCount++
			if manifestCount > 1 {
				return nil, errors.New("APK 包含重复的 AndroidManifest.xml，已拒绝解析")
			}
			manifestFile = f
		}
	}
	if manifestFile == nil {
		return nil, errors.New("APK 缺少 AndroidManifest.xml，不是有效的 Android 安装包")
	}
	if manifestFile.UncompressedSize64 > maxAndroidManifestBytes {
		return nil, errors.New("APK 清单文件体积异常，已拒绝解析")
	}

	rc, err := manifestFile.Open()
	if err != nil {
		return nil, errors.New("读取 APK 清单文件失败")
	}
	defer rc.Close()

	data, err := io.ReadAll(io.LimitReader(rc, maxAndroidManifestBytes+1))
	if err != nil {
		return nil, errors.New("读取 APK 清单内容失败")
	}
	if len(data) > maxAndroidManifestBytes {
		return nil, errors.New("APK 清单文件体积异常，已拒绝解析")
	}

	return parseBinaryAndroidManifest(data)
}

func parseBinaryAndroidManifest(data []byte) (*AndroidApkMeta, error) {
	if len(data) < 8 {
		return nil, errors.New("AndroidManifest.xml 格式无效")
	}
	rootType := binary.LittleEndian.Uint16(data[0:2])
	rootHeaderSize := int(binary.LittleEndian.Uint16(data[2:4]))
	rootSize := int(binary.LittleEndian.Uint32(data[4:8]))
	if rootType != resXMLType || rootHeaderSize < 8 || rootHeaderSize > len(data) {
		return nil, errors.New("AndroidManifest.xml 不是有效的二进制 XML 格式")
	}
	if rootSize > len(data) {
		rootSize = len(data)
	}

	var (
		stringPool  []string
		resourceMap []uint32
	)

	offset := rootHeaderSize
	for offset+8 <= rootSize {
		chunkType := binary.LittleEndian.Uint16(data[offset : offset+2])
		chunkHeaderSize := int(binary.LittleEndian.Uint16(data[offset+2 : offset+4]))
		chunkSize := int(binary.LittleEndian.Uint32(data[offset+4 : offset+8]))
		if chunkHeaderSize < 8 || chunkSize < chunkHeaderSize || offset+chunkSize > rootSize {
			return nil, errors.New("AndroidManifest.xml 数据块损坏")
		}
		chunk := data[offset : offset+chunkSize]

		switch chunkType {
		case resStringPoolType:
			pool, err := parseAXMLStringPool(chunk, chunkHeaderSize)
			if err != nil {
				return nil, err
			}
			stringPool = pool
		case resXMLResourceMapType:
			bodyLen := len(chunk) - chunkHeaderSize
			count := bodyLen / 4
			resourceMap = make([]uint32, count)
			for i := 0; i < count; i++ {
				pos := chunkHeaderSize + i*4
				resourceMap[i] = binary.LittleEndian.Uint32(chunk[pos : pos+4])
			}
		case resXMLStartElementType:
			meta, matched, err := parseManifestStartElement(chunk, chunkHeaderSize, stringPool, resourceMap)
			if err != nil {
				return nil, err
			}
			if matched {
				if meta.PackageName == "" {
					return nil, errors.New("APK 清单中缺少应用包名（package）")
				}
				if meta.VersionCode < 1 {
					return nil, errors.New("APK 清单中缺少有效的整型版本号（versionCode）")
				}
				return meta, nil
			}
		}

		offset += chunkSize
	}

	return nil, errors.New("未在 AndroidManifest.xml 中找到 manifest 根节点")
}

func parseAXMLStringPool(chunk []byte, headerSize int) ([]string, error) {
	if len(chunk) < 28 || headerSize < 28 {
		return nil, errors.New("AndroidManifest.xml 字符串池头损坏")
	}
	stringCount := int(binary.LittleEndian.Uint32(chunk[8:12]))
	flags := binary.LittleEndian.Uint32(chunk[16:20])
	stringsStart := int(binary.LittleEndian.Uint32(chunk[20:24]))
	isUTF8 := (flags & stringPoolFlagUTF8) != 0

	if stringCount < 0 || stringCount > maxAXMLStringCount || stringsStart < headerSize || stringsStart > len(chunk) {
		return nil, errors.New("AndroidManifest.xml 字符串池边界无效")
	}
	offsetsEnd := headerSize + stringCount*4
	if offsetsEnd > len(chunk) {
		return nil, errors.New("AndroidManifest.xml 字符串索引表越界")
	}

	out := make([]string, stringCount)
	decodedCache := make(map[int]string)
	totalDecodedBytes := 0
	for i := 0; i < stringCount; i++ {
		rel := int(binary.LittleEndian.Uint32(chunk[headerSize+i*4 : headerSize+i*4+4]))
		pos := stringsStart + rel
		if pos < stringsStart || pos >= len(chunk) {
			return nil, errors.New("AndroidManifest.xml 字符串偏移越界")
		}
		if cached, ok := decodedCache[pos]; ok {
			out[i] = cached
			continue
		}
		var (
			s   string
			err error
		)
		if isUTF8 {
			s, err = decodeAXMLUTF8String(chunk, pos)
		} else {
			s, err = decodeAXMLUTF16String(chunk, pos)
		}
		if err != nil {
			return nil, err
		}
		totalDecodedBytes += len(s)
		if totalDecodedBytes > maxAXMLDecodedBytes {
			return nil, errors.New("AndroidManifest.xml 字符串池解码体积异常，已拒绝解析")
		}
		decodedCache[pos] = s
		out[i] = s
	}
	return out, nil
}

func decodeAXMLUTF8String(buf []byte, pos int) (string, error) {
	// Skip UTF-16 character length (1 or 2 bytes)
	if pos >= len(buf) {
		return "", errors.New("AndroidManifest.xml UTF-8 字符串截断")
	}
	if buf[pos]&0x80 != 0 {
		pos += 2
	} else {
		pos++
	}
	// Read UTF-8 byte length (1 or 2 bytes)
	if pos >= len(buf) {
		return "", errors.New("AndroidManifest.xml UTF-8 长度截断")
	}
	var byteLen int
	if buf[pos]&0x80 != 0 {
		if pos+1 >= len(buf) {
			return "", errors.New("AndroidManifest.xml UTF-8 扩展长度截断")
		}
		byteLen = (int(buf[pos]&0x7f) << 8) | int(buf[pos+1])
		pos += 2
	} else {
		byteLen = int(buf[pos])
		pos++
	}
	if pos+byteLen > len(buf) {
		return "", errors.New("AndroidManifest.xml UTF-8 字符串内容越界")
	}
	return string(buf[pos : pos+byteLen]), nil
}

func decodeAXMLUTF16String(buf []byte, pos int) (string, error) {
	if pos+2 > len(buf) {
		return "", errors.New("AndroidManifest.xml UTF-16 长度截断")
	}
	first := int(binary.LittleEndian.Uint16(buf[pos : pos+2]))
	var charLen int
	if first&0x8000 != 0 {
		if pos+4 > len(buf) {
			return "", errors.New("AndroidManifest.xml UTF-16 扩展长度截断")
		}
		second := int(binary.LittleEndian.Uint16(buf[pos+2 : pos+4]))
		charLen = ((first & 0x7fff) << 16) | second
		pos += 4
	} else {
		charLen = first
		pos += 2
	}
	if pos+charLen*2 > len(buf) {
		return "", errors.New("AndroidManifest.xml UTF-16 字符串内容越界")
	}
	units := make([]uint16, charLen)
	for i := 0; i < charLen; i++ {
		units[i] = binary.LittleEndian.Uint16(buf[pos+i*2 : pos+i*2+2])
	}
	return string(utf16.Decode(units)), nil
}

func parseManifestStartElement(chunk []byte, headerSize int, pool []string, resMap []uint32) (*AndroidApkMeta, bool, error) {
	// ResXMLTree_attrExt starts right after ResXMLTree_node header (16 bytes)
	if len(chunk) < headerSize+20 {
		return nil, false, errors.New("AndroidManifest.xml 元素节点损坏")
	}
	body := chunk[headerSize:]
	nameIdx := int(int32(binary.LittleEndian.Uint32(body[4:8])))
	if nameIdx < 0 || nameIdx >= len(pool) || pool[nameIdx] != "manifest" {
		return nil, false, nil
	}

	attrStart := int(binary.LittleEndian.Uint16(body[8:10]))
	attrSize := int(binary.LittleEndian.Uint16(body[10:12]))
	attrCount := int(binary.LittleEndian.Uint16(body[12:14]))
	if attrSize < 20 || attrStart < 20 || attrStart+attrCount*attrSize > len(body) {
		return nil, false, errors.New("AndroidManifest.xml manifest 属性表损坏")
	}

	var (
		meta            AndroidApkMeta
		versionCodeLow  uint32
		hasVersionLow   bool
		versionCodeHigh uint32
		hasVersionHigh  bool
	)

	for i := 0; i < attrCount; i++ {
		attr := body[attrStart+i*attrSize : attrStart+i*attrSize+20]
		attrNameIdx := int(int32(binary.LittleEndian.Uint32(attr[4:8])))
		rawValIdx := int(int32(binary.LittleEndian.Uint32(attr[8:12])))
		dataType := attr[15]
		dataVal := binary.LittleEndian.Uint32(attr[16:20])

		var attrName string
		if attrNameIdx >= 0 && attrNameIdx < len(pool) {
			attrName = pool[attrNameIdx]
		}
		var resID uint32
		if attrNameIdx >= 0 && attrNameIdx < len(resMap) {
			resID = resMap[attrNameIdx]
		}

		readStringAttr := func() string {
			if rawValIdx >= 0 && rawValIdx < len(pool) {
				return strings.TrimSpace(pool[rawValIdx])
			}
			if dataType == attrTypeString {
				idx := int(int32(dataVal))
				if idx >= 0 && idx < len(pool) {
					return strings.TrimSpace(pool[idx])
				}
			}
			if dataType == attrTypeIntDec || dataType == attrTypeIntHex {
				return strconv.FormatInt(int64(int32(dataVal)), 10)
			}
			return ""
		}

		readUint32Attr := func() (uint32, bool) {
			if dataType == attrTypeIntDec || dataType == attrTypeIntHex {
				return dataVal, true
			}
			if s := readStringAttr(); s != "" {
				if parsed, err := strconv.ParseInt(s, 10, 64); err == nil && parsed >= 0 {
					return uint32(parsed), true
				}
			}
			return 0, false
		}

		switch {
		case attrName == "package":
			meta.PackageName = readStringAttr()
		case resID == androidAttrVersionCode || attrName == "versionCode":
			if v, ok := readUint32Attr(); ok {
				versionCodeLow = v
				hasVersionLow = true
			}
		case resID == androidAttrVersionCodeMajor || attrName == "versionCodeMajor":
			if v, ok := readUint32Attr(); ok {
				versionCodeHigh = v
				hasVersionHigh = true
			}
		case resID == androidAttrVersionName || attrName == "versionName":
			meta.VersionName = readStringAttr()
		}
	}

	if hasVersionHigh {
		meta.VersionCode = (int64(versionCodeHigh) << 32) | int64(versionCodeLow)
	} else if hasVersionLow {
		meta.VersionCode = int64(int32(versionCodeLow))
	}

	return &meta, true, nil
}

// ValidateAndroidApkConsistency ensures an APK matches expected package name and form version metadata.
func ValidateAndroidApkConsistency(meta *AndroidApkMeta, expectedPackage string, expectedVersionCode int64, expectedVersionName string) error {
	if meta == nil {
		return errors.New("无法解析 Android APK 清单信息")
	}
	pkg := strings.TrimSpace(expectedPackage)
	if pkg != "" && meta.PackageName != pkg {
		return fmt.Errorf("APK 包名不匹配（检测到 %s，期望 %s），请确认上传了正确应用的安装包", meta.PackageName, pkg)
	}
	if expectedVersionCode > 0 && meta.VersionCode != expectedVersionCode {
		return fmt.Errorf(
			"安装包实际整型版本号为 %d（v%s），与表单填写的 %d 不一致，已阻止保存以防客户端进入更新死循环",
			meta.VersionCode, meta.VersionName, expectedVersionCode,
		)
	}
	trimmedExpectedName := strings.TrimSpace(expectedVersionName)
	if trimmedExpectedName != "" && meta.VersionName != "" && meta.VersionName != trimmedExpectedName {
		return fmt.Errorf(
			"安装包实际展示版本号为 %s，与表单填写的 %s 不一致，请核对后重试",
			meta.VersionName, trimmedExpectedName,
		)
	}
	return nil
}
