package ui

import (
	"bytes"
	"errors"
	"fmt"
	"image"
	"math"
	"math/big"
	"net/http"
	"reflect"
	"strconv"
	"sync/atomic"

	"zhengshi-wms-windowsapp/internal/api"
)

const (
	maxSafeImageDimension = 12000
	maxSafeImagePixels    = int64(50_000_000)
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

// safeSyncIfOpen adds an atomic lifecycle flag check before and inside UI-thread dispatch.
func safeSyncIfOpen(target syncTarget, closed *atomic.Bool, fn func()) {
	if closed != nil && closed.Load() {
		return
	}
	safeSync(target, func() {
		if closed != nil && closed.Load() {
			return
		}
		fn()
	})
}

// safeDecodeImage inspects image dimensions via DecodeConfig before decoding pixels,
// preventing oversized/malicious images from causing out-of-memory crashes.
func safeDecodeImage(data []byte) (image.Image, error) {
	cfg, _, err := image.DecodeConfig(bytes.NewReader(data))
	if err != nil {
		return nil, err
	}
	if cfg.Width <= 0 || cfg.Height <= 0 {
		return nil, fmt.Errorf("图片尺寸无效 (%dx%d)", cfg.Width, cfg.Height)
	}
	if cfg.Width > maxSafeImageDimension || cfg.Height > maxSafeImageDimension || int64(cfg.Width)*int64(cfg.Height) > maxSafeImagePixels {
		return nil, fmt.Errorf("图片分辨率过大 (%dx%d)，超过安全解码上限", cfg.Width, cfg.Height)
	}
	decoded, _, err := image.Decode(bytes.NewReader(data))
	if err != nil {
		return nil, err
	}
	return decoded, nil
}

func isFiniteFloat(value float64) bool {
	return !math.IsNaN(value) && !math.IsInf(value, 0)
}

func exactRatFromFloat(value float64) *big.Rat {
	if !isFiniteFloat(value) {
		return new(big.Rat)
	}
	text := strconv.FormatFloat(value, 'f', -1, 64)
	r, ok := new(big.Rat).SetString(text)
	if !ok {
		return new(big.Rat)
	}
	return r
}

// isDeterministicClientError reports whether err is a definitive 4xx server rejection
// (such as validation failure or conflict), so write dialogs can show the exact reason
// and keep user input instead of closing with an "unknown outcome" message.
func isDeterministicClientError(err error) bool {
	var bizErr *api.BusinessError
	return errors.As(err, &bizErr) && bizErr.Code >= http.StatusBadRequest && bizErr.Code < http.StatusInternalServerError
}
