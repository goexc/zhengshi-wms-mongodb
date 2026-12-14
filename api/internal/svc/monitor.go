package svc

import (
	"context"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/event"
)

const defaultSlowQueryThreshold = 500 * time.Millisecond

// NewSlowQueryMonitor returns a MongoDB CommandMonitor that logs slow commands
// (>= threshold) and unexpected command failures without recording sensitive filters/PII.
func NewSlowQueryMonitor(threshold time.Duration, onEvent func(ctx context.Context, cmdName string, dur time.Duration, failed bool, errMsg string)) *event.CommandMonitor {
	if threshold <= 0 {
		threshold = defaultSlowQueryThreshold
	}
	if onEvent == nil {
		onEvent = func(ctx context.Context, cmdName string, dur time.Duration, failed bool, errMsg string) {
			if failed {
				logx.WithContext(ctx).Errorf("[MongoMonitor] command=%s duration_ms=%d failed=true err=%s", cmdName, dur.Milliseconds(), errMsg)
				return
			}
			logx.WithContext(ctx).Slowf("[MongoMonitor] slow_command=%s duration_ms=%d threshold_ms=%d", cmdName, dur.Milliseconds(), threshold.Milliseconds())
		}
	}
	return &event.CommandMonitor{
		Succeeded: func(ctx context.Context, evt *event.CommandSucceededEvent) {
			if evt == nil {
				return
			}
			if evt.Duration >= threshold {
				onEvent(ctx, evt.CommandName, evt.Duration, false, "")
			}
		},
		Failed: func(ctx context.Context, evt *event.CommandFailedEvent) {
			if evt == nil {
				return
			}
			// 忽略常规心跳/取消或重复键预期业务冲突噪音，仅在慢失败或非预期底层错误时记录
			msg := strings.TrimSpace(evt.Failure)
			if evt.Duration >= threshold || (evt.CommandName != "isMaster" && evt.CommandName != "hello" && !strings.Contains(msg, "DuplicateKey") && !strings.Contains(msg, "context canceled")) {
				onEvent(ctx, evt.CommandName, evt.Duration, true, msg)
			}
		},
	}
}
