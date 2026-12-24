package timex

import (
	"errors"
	"fmt"
	"strings"
	"time"
)

const (
	// DateLayout 统一业务自然日字符串格式（ISO-8601 日期）。
	DateLayout = "2006-01-02"

	minBizYear = 1970
	maxBizYear = 2099
)

// BeijingZone 全系统统一业务时区：Asia/Shanghai（UTC+8）。
var BeijingZone = loadBeijingZone()

func loadBeijingZone() *time.Location {
	loc, err := time.LoadLocation("Asia/Shanghai")
	if err != nil {
		return time.FixedZone("CST", 8*3600)
	}
	return loc
}

// IsValidDate 严格校验字符串是否为合法公历 YYYY-MM-DD（不含前后空白，拒绝 2026-02-30 等非法日期）。
func IsValidDate(raw string) bool {
	if len(raw) != len(DateLayout) {
		return false
	}
	t, err := time.ParseInLocation(DateLayout, raw, BeijingZone)
	if err != nil {
		return false
	}
	if t.Year() < minBizYear || t.Year() > maxBizYear {
		return false
	}
	return t.Format(DateLayout) == raw
}

// ParseDateStart 将 YYYY-MM-DD 解析为北京时间当日 00:00:00 的 Unix 秒时间戳。
func ParseDateStart(raw string) (int64, error) {
	s := strings.TrimSpace(raw)
	if !IsValidDate(s) {
		return 0, fmt.Errorf("日期格式错误，请使用 %s", DateLayout)
	}
	t, err := time.ParseInLocation(DateLayout, s, BeijingZone)
	if err != nil {
		return 0, fmt.Errorf("日期格式错误，请使用 %s", DateLayout)
	}
	return t.Unix(), nil
}

// ParseDateEnd 将 YYYY-MM-DD 解析为北京时间当日 23:59:59 的 Unix 秒时间戳。
func ParseDateEnd(raw string) (int64, error) {
	start, err := ParseDateStart(raw)
	if err != nil {
		return 0, err
	}
	return start + 86399, nil
}

// ParseOptionalDateStart 允许空串（返回 0）；非空时解析为北京时间当日 00:00:00。
func ParseOptionalDateStart(raw string) (int64, error) {
	s := strings.TrimSpace(raw)
	if s == "" {
		return 0, nil
	}
	return ParseDateStart(s)
}

// ParseOptionalDateEnd 允许空串（返回 0）；非空时解析为北京时间当日 23:59:59。
func ParseOptionalDateEnd(raw string) (int64, error) {
	s := strings.TrimSpace(raw)
	if s == "" {
		return 0, nil
	}
	return ParseDateEnd(s)
}

// ParseDateRange 解析起止 YYYY-MM-DD，分别转为北京时间 00:00:00 与 23:59:59，并校验起点不晚于终点。
func ParseDateRange(startRaw, endRaw string, required bool) (int64, int64, error) {
	startStr := strings.TrimSpace(startRaw)
	endStr := strings.TrimSpace(endRaw)
	if required && (startStr == "" || endStr == "") {
		return 0, 0, errors.New("起始日期和截止日期不能为空")
	}
	startUnix, err := ParseOptionalDateStart(startStr)
	if err != nil {
		return 0, 0, fmt.Errorf("起始%s", err.Error())
	}
	endUnix, err := ParseOptionalDateEnd(endStr)
	if err != nil {
		return 0, 0, fmt.Errorf("截止%s", err.Error())
	}
	if startUnix > 0 && endUnix > 0 && startUnix > endUnix {
		return 0, 0, errors.New("起始日期不能晚于截止日期")
	}
	return startUnix, endUnix, nil
}

// StartOfDayUnix 返回任意 Unix 秒对应北京时间当日 00:00:00 的 Unix 秒。
func StartOfDayUnix(ts int64) int64 {
	t := time.Unix(ts, 0).In(BeijingZone)
	return time.Date(t.Year(), t.Month(), t.Day(), 0, 0, 0, 0, BeijingZone).Unix()
}

// EndOfDayUnix 返回任意 Unix 秒对应北京时间当日 23:59:59 的 Unix 秒。
func EndOfDayUnix(ts int64) int64 {
	return StartOfDayUnix(ts) + 86399
}

// FormatDate 将 Unix 秒格式化为北京时间 YYYY-MM-DD；ts <= 0 返回空串。
func FormatDate(ts int64) string {
	if ts <= 0 {
		return ""
	}
	return time.Unix(ts, 0).In(BeijingZone).Format(DateLayout)
}

// DayKey 返回北京时间自然日整数键（YYYYMMDD），用于按日比较与对账分桶。
func DayKey(ts int64) int {
	if ts <= 0 {
		return 0
	}
	t := time.Unix(ts, 0).In(BeijingZone)
	return t.Year()*10000 + int(t.Month())*100 + t.Day()
}
