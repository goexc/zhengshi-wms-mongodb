package jwtx

import (
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"strings"

	"github.com/golang-jwt/jwt/v4"
)

// ContextTokenKey 是全局中间件写入请求上下文的原始 token 键，供登出等逻辑使用。
const ContextTokenKey = "token"

const revokedTokenKeyPrefix = "token:revoked:"

// ExtractToken 从 Authorization 头取出 token，兼容带或不带 "Bearer " 前缀两种写法（与 go-zero 的解析一致）。
func ExtractToken(authorization string) string {
	token := strings.TrimSpace(authorization)
	if len(token) > 7 && strings.EqualFold(token[:7], "bearer ") {
		token = strings.TrimSpace(token[7:])
	}
	return token
}

// RevokedTokenKey 返回已登出 token 在 Redis 中的键。只保存哈希，不保存 token 原文。
func RevokedTokenKey(token string) string {
	sum := sha256.Sum256([]byte(token))
	return revokedTokenKeyPrefix + hex.EncodeToString(sum[:])
}

// ExpiresAt 读取 token 的 exp（Unix 秒）。调用方必须确保 token 已经过签名校验（go-zero jwt 中间件已完成）。
func ExpiresAt(token string) (int64, error) {
	claims := jwt.MapClaims{}
	if _, _, err := jwt.NewParser().ParseUnverified(token, claims); err != nil {
		return 0, err
	}
	switch exp := claims["exp"].(type) {
	case float64:
		return int64(exp), nil
	case int64:
		return exp, nil
	default:
		return 0, errors.New("token 缺少 exp")
	}
}

// TokenVersion 读取 token 的 tv（令牌版本）声明；未携带时返回 0 以兼容历史已签发令牌。
// 调用方必须确保 token 已经过签名校验（go-zero jwt 中间件已完成）。
func TokenVersion(token string) int64 {
	claims := jwt.MapClaims{}
	if _, _, err := jwt.NewParser().ParseUnverified(token, claims); err != nil {
		return 0
	}
	switch tv := claims["tv"].(type) {
	case float64:
		return int64(tv)
	case int64:
		return tv
	default:
		return 0
	}
}
