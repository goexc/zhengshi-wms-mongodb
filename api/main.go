package main

import (
	"api/internal/config"
	"api/internal/handler"
	"api/internal/logic/app_version"
	materialdelivery "api/internal/logic/material/delivery"
	"api/internal/svc"
	"api/pkg/jwtx"
	"api/pkg/permissionx"
	"context"
	"errors"
	"flag"
	"fmt"
	"github.com/zeromicro/go-zero/core/conf"
	"github.com/zeromicro/go-zero/core/logx"
	"github.com/zeromicro/go-zero/rest"
	"github.com/zeromicro/go-zero/rest/router"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"net/http"
	"path"
	"strings"
	"time"
)

var configFile = flag.String("f", "etc/main.yaml", "the config file")

func main() {
	flag.Parse()

	logx.DisableStat()

	var c config.Config
	conf.MustLoad(*configFile, &c)
	if err := c.ValidateSecurity(); err != nil {
		logx.Must(err)
	}

	ctx := svc.NewServiceContext(c)
	defer func() {
		materialdelivery.StopRebuildWorker()
		if ctx.Enforcer != nil {
			ctx.Enforcer.StopAutoLoadPolicy()
		}
		if ctx.DBClient != nil {
			shutCtx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
			defer cancel()
			_ = ctx.DBClient.Disconnect(shutCtx)
		}
	}()
	baseRouter := app_version.NewDownloadRouter(router.NewRouter(), ctx)
	server := rest.MustNewServer(
		c.RestConf,
		rest.WithRouter(baseRouter),
		rest.WithNotFoundHandler(nil),
		rest.WithCors(),
	)
	//server := rest.MustNewServer(c.RestConf, rest.WithCustomCors(nil, func(w http.ResponseWriter) {
	//	w.Header().Set("Access-Control-Allow-Origin", "*")
	//	w.Header().Set("Access-Control-Allow-Headers", "*")
	//	w.Header().Set("Access-Control-Allow-Methods", "GET, POST, PUT, DELETE, OPTIONS, PATCH")
	//	w.Header().Set("Access-Control-Expose-Headers", "Authorization,DNT,User-Agent,X-Requested-With,If-Modified-Since,Cache-Control,Content-Type,Range, Content-Length, Access-Control-Allow-Origin, Access-Control-Allow-Headers")
	//	w.Header().Set("Access-Control-Allow-Credentials", "true")
	//}, "*"))
	defer server.Stop()

	handler.RegisterHandlers(server, ctx)
	server.AddRoute(
		rest.Route{
			Method:  http.MethodPost,
			Path:    "/app/version/upload",
			Handler: app_version.UploadHandler(ctx),
		},
		rest.WithJwt(c.Auth.AccessSecret),
		rest.WithMaxBytes(app_version.MaxUploadBytes(ctx)+(2<<20)),
		rest.WithTimeout(5*time.Minute),
	)

	//全局中间件
	server.Use(func(next http.HandlerFunc) http.HandlerFunc {
		return func(w http.ResponseWriter, r *http.Request) { //如果是跨域预检请求，那就别再继续执行。
			//业务逻辑
			//1.demo环境配置，防止增、删、改操作
			//switch r.Method {
			//case "GET", "OPTIONS":
			//case "POST":
			//	if r.URL.Path != "/auth/login" {
			//		w.Write([]byte(`{"code": 200, "msg":"成功"}`))
			//		return
			//	}
			//default:
			//	w.Write([]byte(`{"code": 200, "msg":"成功"}`))
			//	return
			//}

			//2.权限校验
			//2.0 api白名单（先对路径做规范化，避免尾斜杠绕过精确匹配）
			cleanPath := path.Clean(r.URL.Path)
			writeJSON := func(body string) {
				w.Header().Set("Content-Type", "application/json; charset=utf-8")
				_, _ = w.Write([]byte(body))
			}

			whitelist := []string{"/auth/login", "/auth/register"}
			for _, white := range whitelist {
				if white == cleanPath {
					next(w, r)
					return
				}
			}
			if r.Method == http.MethodGet && cleanPath == "/app/version/check" {
				next(w, r)
				return
			}
			//2.1 提取用户id
			uid, _ := r.Context().Value("uid").(string)
			uid = strings.TrimSpace(uid)
			if uid == "" {
				writeJSON(`{"code": 401, "msg":"请登录"}`)
				return
			}

			//2.2 已登出（吊销）的 token 一律拒绝。Redis 故障时放行并记录错误，避免缓存故障导致整个系统不可用。
			token := jwtx.ExtractToken(r.Header.Get("Authorization"))
			if token != "" {
				var revoked string
				revokeErr := ctx.Cache.GetCtx(r.Context(), jwtx.RevokedTokenKey(token), &revoked)
				switch {
				case revokeErr == nil:
					writeJSON(`{"code": 401, "msg":"登录已失效，请重新登录"}`)
					return
				case !errors.Is(revokeErr, mongo.ErrNoDocuments):
					logx.WithContext(r.Context()).Errorf("查询token吊销状态失败[user_%s]: %v", uid, revokeErr)
				}
				r = r.WithContext(context.WithValue(r.Context(), jwtx.ContextTokenKey, token))
			}

			//2.2.1 校验用户当前状态与令牌版本（禁用、软删、改密、角色变更后旧 token 立即失效）
			uidObj, uidErr := primitive.ObjectIDFromHex(uid)
			if uidErr != nil {
				writeJSON(`{"code": 401, "msg":"登录已失效，请重新登录"}`)
				return
			}
			var currentUser struct {
				Status       string `bson:"status"`
				TokenVersion int64  `bson:"token_version"`
			}
			userErr := ctx.UserModel.FindOne(
				r.Context(),
				bson.M{"_id": uidObj},
				options.FindOne().SetProjection(bson.M{"status": 1, "token_version": 1}),
			).Decode(&currentUser)
			switch {
			case userErr == nil:
				if currentUser.Status != "启用" {
					writeJSON(`{"code": 401, "msg":"账号已禁用或已删除，请重新登录"}`)
					return
				}
				if token != "" && jwtx.TokenVersion(token) != currentUser.TokenVersion {
					writeJSON(`{"code": 401, "msg":"登录已失效，请重新登录"}`)
					return
				}
			case errors.Is(userErr, mongo.ErrNoDocuments):
				writeJSON(`{"code": 401, "msg":"账号不存在或已删除，请重新登录"}`)
				return
			default:
				logx.WithContext(r.Context()).Errorf("校验用户会话状态失败[user_%s]: %v", uid, userErr)
				writeJSON(`{"code": 500, "msg":"服务内部错误"}`)
				return
			}

			// 已认证用户始终允许退出登录，避免未单独授权 /auth/logout 时无法吊销自身 token
			if r.Method == http.MethodPost && cleanPath == "/auth/logout" {
				next(w, r)
				return
			}

			//2.3 权限校验（仅统计数据库处于“启用”状态的角色）
			permissionPath, permissionMethod := permissionx.Target(cleanPath, r.Method)
			has, err := ctx.EnforceEnabledRoles(r.Context(), uid, permissionPath, permissionMethod)
			if err != nil {
				logx.WithContext(r.Context()).Errorf("权限校验[user_%s][%s][%s]: %v", uid, r.Method, cleanPath, err)
				writeJSON(`{"code": 500, "msg":"服务内部错误"}`)
				return
			}
			if !has {
				logx.WithContext(r.Context()).Errorf("[user_%s]权限校验[%s][%s]不通过", uid, r.Method, cleanPath)
				writeJSON(`{"code": 403, "msg":"没有权限"}`)
				return
			}

			next(w, r)
		}
	})

	fmt.Printf("Starting server at %s:%d...\n", c.Host, c.Port)
	server.StartWithOpts(func(svr *http.Server) {
		svr.WriteTimeout = 10 * time.Minute
	})
}
