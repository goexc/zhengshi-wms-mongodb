package config

import (
	"fmt"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"github.com/zeromicro/go-zero/core/stores/cache"
	"github.com/zeromicro/go-zero/rest"
)

type Config struct {
	rest.RestConf
	CacheRedis cache.NodeConf
	Auth       struct {
		AccessSecret string
		AccessExpire int64
	}
	Salt   string
	Avatar string
	Casbin struct {
		Redis string
		Pass  string
		Conf  string
	}
	MongoDB struct {
		URI      string
		UserName string
		Password string
		Database string
	}
	Ids struct {
		SystemInit string //系统初始化步骤id
		Company    string //企业id
		Department string //顶级部门：企业id
		Role       string //系统管理角色id
		User       string //系统管理员
	}
	Collections struct {
		SystemInit string
		Company    string
		User       string
		Api        string
		Menu       string
		Department string
		Role       string
		RoleMenu   string
		Supplier   string
	}
	OSS struct {
		EndPoint        string `json:",optional"`
		AccessKeyID     string `json:",optional"`
		AccessKeySecret string `json:",optional"`
		Bucket          string `json:",optional"`
		Domain          string `json:",optional"`
	} `json:",optional"`
	COS struct {
		EndPoint  string
		SecretID  string
		SecretKey string
		Bucket    string
		Domain    string
	}
	AppRelease struct {
		Dir                string `json:",optional"`
		MaxUploadMB        int64  `json:",default=150"`
		KeepLatestFiles    int    `json:",default=3"`
		PublicBaseUrl      string `json:",optional"`
		AndroidPackageName string `json:",optional"`
	} `json:",optional"`
	Observability struct {
		SlowQueryMs   int64 `json:",default=500"`
		SlowRequestMs int64 `json:",default=1500"`
	} `json:",optional"`
}

// ValidateSecurity fails fast when critical cryptographic configuration is missing.
func (c Config) ValidateSecurity() error {
	secret := strings.TrimSpace(c.Auth.AccessSecret)
	salt := strings.TrimSpace(c.Salt)
	if secret == "" {
		return fmt.Errorf("Auth.AccessSecret 不能为空")
	}
	if salt == "" {
		return fmt.Errorf("Salt 不能为空")
	}
	if len(secret) < 16 {
		logx.Errorf("[SecurityWarning] Auth.AccessSecret 长度不足 16 位，建议尽快升级为 >=32 位高熵随机密钥")
	}
	if len(salt) < 16 {
		logx.Errorf("[SecurityWarning] Salt 长度不足 16 位，建议尽快升级为 >=32 位高熵随机盐")
	}
	return nil
}
