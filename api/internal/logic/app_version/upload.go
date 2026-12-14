package app_version

import (
	"api/internal/svc"
	"api/internal/types"
	"api/pkg/code"
	"errors"
	"io"
	"net/http"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"github.com/zeromicro/go-zero/rest/httpx"
)

// UploadHandler handles streaming APK upload to local configured release directory.
// Registered independently in main.go to preserve goctl-generated handler isolation.
func UploadHandler(svcCtx *svc.ServiceContext) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		resp := &types.AppVersionUploadResponse{Code: http.StatusBadRequest}

		dir, err := ReleaseDir(svcCtx)
		if err != nil {
			logx.WithContext(r.Context()).Errorf("resolve release dir failed: %v", err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务端安装包目录配置异常"
			httpx.OkJsonCtx(r.Context(), w, resp)
			return
		}

		maxBytes := MaxUploadBytes(svcCtx)
		r.Body = http.MaxBytesReader(w, r.Body, maxBytes+(2<<20))

		mr, err := r.MultipartReader()
		if err != nil {
			resp.Msg = "上传请求格式错误，请使用 multipart/form-data 上传安装包"
			httpx.OkJsonCtx(r.Context(), w, resp)
			return
		}

		platform := strings.ToLower(strings.TrimSpace(r.URL.Query().Get("platform")))
		if platform == "" {
			platform = code.AppPlatformAndroid
		}
		if !code.IsValidAppPlatform(platform) {
			resp.Msg = "仅支持 Android / Windows 平台安装包上传"
			httpx.OkJsonCtx(r.Context(), w, resp)
			return
		}

		var uploaded *UploadedApkInfo
		for {
			part, nextErr := mr.NextPart()
			if errors.Is(nextErr, io.EOF) {
				break
			}
			if nextErr != nil {
				var maxErr *http.MaxBytesError
				if errors.As(nextErr, &maxErr) {
					resp.Msg = "安装包大小超过服务端限制"
				} else {
					logx.WithContext(r.Context()).Errorf("read upload multipart failed: %v", nextErr)
					resp.Msg = "读取上传文件失败，请重试"
				}
				httpx.OkJsonCtx(r.Context(), w, resp)
				return
			}

			formName := part.FormName()
			if formName != "file" && formName != "files" {
				_ = part.Close()
				continue
			}

			info, saveErr := SaveUploadedPackageWithExpectedPkg(dir, part, part.FileName(), platform, ExpectedAndroidPackageName(svcCtx), maxBytes)
			_ = part.Close()
			if saveErr != nil {
				resp.Msg = saveErr.Error()
				httpx.OkJsonCtx(r.Context(), w, resp)
				return
			}
			uploaded = info
			break
		}

		if uploaded == nil {
			resp.Msg = "请选择要上传的安装包文件"
			httpx.OkJsonCtx(r.Context(), w, resp)
			return
		}

		resp.Code = http.StatusOK
		resp.Msg = "上传成功"
		resp.Data = types.AppVersionUploadData{
			FileName:          uploaded.FileName,
			OriginalFileName:  uploaded.OriginalFileName,
			FileSize:          uploaded.FileSize,
			Sha256:            uploaded.Sha256,
			ParsedPackageName: uploaded.ParsedPackageName,
			ParsedVersionName: uploaded.ParsedVersionName,
			ParsedVersionCode: uploaded.ParsedVersionCode,
		}
		httpx.OkJsonCtx(r.Context(), w, resp)
	}
}
