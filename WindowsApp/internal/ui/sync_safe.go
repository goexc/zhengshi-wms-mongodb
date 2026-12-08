package ui

import (
	"errors"
	"net/http"
	"reflect"

	"zhengshi-wms-windowsapp/internal/api"
)

type syncTarget interface {
	IsDisposed() bool
	Synchronize(f func())
}

// safeSync executes fn on the UI thread of target only when target is still alive,
// preventing panics or silent Win32 errors when background goroutines finish after close.
func safeSync(target syncTarget, fn func()) {
	if target == nil || fn == nil {
		return
	}
	rv := reflect.ValueOf(target)
	if rv.Kind() == reflect.Ptr && rv.IsNil() {
		return
	}
	if target.IsDisposed() {
		return
	}
	target.Synchronize(func() {
		if target.IsDisposed() {
			return
		}
		fn()
	})
}

// isDeterministicClientError reports whether err is a definitive 4xx server rejection
// (such as validation failure or conflict), so write dialogs can show the exact reason
// and keep user input instead of closing with an "unknown outcome" message.
func isDeterministicClientError(err error) bool {
	var bizErr *api.BusinessError
	return errors.As(err, &bizErr) && bizErr.Code >= http.StatusBadRequest && bizErr.Code < http.StatusInternalServerError
}
