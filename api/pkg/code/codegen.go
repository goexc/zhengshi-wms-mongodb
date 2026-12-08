package code

import (
	"fmt"
	"sync/atomic"
	"time"
)

var (
	lastOutboundOrderMilli       atomic.Int64
	lastCustomerTransactionMilli atomic.Int64
)

func nextUniqueMilli(last *atomic.Int64) time.Time {
	now := time.Now().UnixMilli()
	for {
		prev := last.Load()
		next := now
		if next <= prev {
			next = prev + 1
		}
		if last.CompareAndSwap(prev, next) {
			return time.UnixMilli(next)
		}
	}
}

// NextOutboundOrderCode generates a monotonic outbound order code (O-YYYYMMDD-HH-mm-ss-SSS)
// using a single timestamp read to avoid second-boundary skew and same-millisecond collisions.
func NextOutboundOrderCode() string {
	t := nextUniqueMilli(&lastOutboundOrderMilli)
	return fmt.Sprintf("O-%s-%03d", t.Format("20060102-15-04-05"), t.UnixMilli()%1000)
}

// NextCustomerTransactionCode generates a monotonic customer transaction code (CT-YYYY-MM-DD-HH-mm-ss-SSS).
func NextCustomerTransactionCode() string {
	t := nextUniqueMilli(&lastCustomerTransactionMilli)
	return fmt.Sprintf("CT-%s-%03d", t.Format("2006-01-02-15-04-05"), t.UnixMilli()%1000)
}
