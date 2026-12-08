package app_version

import (
	"api/internal/svc"
	"net/http"

	"github.com/zeromicro/go-zero/rest/httpx"
)

type downloadRouter struct {
	httpx.Router
	handler http.HandlerFunc
}

// NewDownloadRouter wraps a go-zero router so GET/HEAD /app/version/download bypasses
// go-zero's TimeoutHandler in-memory buffer and streams APK bytes directly to the client.
func NewDownloadRouter(base httpx.Router, svcCtx *svc.ServiceContext) httpx.Router {
	return &downloadRouter{
		Router:  base,
		handler: DownloadHandler(svcCtx),
	}
}

func (d *downloadRouter) ServeHTTP(w http.ResponseWriter, r *http.Request) {
	if r.URL.Path == DownloadRoutePath && (r.Method == http.MethodGet || r.Method == http.MethodHead) {
		d.handler(w, r)
		return
	}
	d.Router.ServeHTTP(w, r)
}
