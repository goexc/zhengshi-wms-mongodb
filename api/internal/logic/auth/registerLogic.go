package auth

import (
	"api/model"
	"api/pkg/cryptx"
	"context"
	"errors"
	"fmt"
	"net/http"
	"time"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type RegisterLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewRegisterLogic(ctx context.Context, svcCtx *svc.ServiceContext) *RegisterLogic {
	return &RegisterLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

// errRegisterRejected 表示注册在事务内被业务规则拒绝，需要回滚并把响应原样返回。
var errRegisterRejected = errors.New("register rejected")

type registerIds struct {
	user, department, company, role primitive.ObjectID
}

func (l *RegisterLogic) parseRegisterIds() (registerIds, error) {
	var ids registerIds
	var err error
	if ids.user, err = primitive.ObjectIDFromHex(l.svcCtx.Config.Ids.User); err != nil {
		return ids, fmt.Errorf("解析根账号id: %w", err)
	}
	if ids.department, err = primitive.ObjectIDFromHex(l.svcCtx.Config.Ids.Department); err != nil {
		return ids, fmt.Errorf("解析顶级部门id: %w", err)
	}
	if ids.company, err = primitive.ObjectIDFromHex(l.svcCtx.Config.Ids.Company); err != nil {
		return ids, fmt.Errorf("解析企业id: %w", err)
	}
	if ids.role, err = primitive.ObjectIDFromHex(l.svcCtx.Config.Ids.Role); err != nil {
		return ids, fmt.Errorf("解析系统管理角色id: %w", err)
	}
	return ids, nil
}

// Register 仅用于全新系统的首次初始化：系统中没有任何账号时，创建企业、顶级部门、系统管理角色和根账号。
// 该接口是公开接口，因此绝不删除任何已有数据；只要系统中已存在账号就拒绝。
func (l *RegisterLogic) Register(req *types.RegisterRequest) (resp *types.RegisterResponse, err error) {
	ids, err := l.parseRegisterIds()
	if err != nil {
		l.Errorf("注册根账号配置错误: %v", err)
		return &types.RegisterResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}

	session, err := l.svcCtx.DBClient.StartSession()
	if err != nil {
		l.Errorf("注册根账号创建会话: %v", err)
		return &types.RegisterResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}
	defer session.EndSession(l.ctx)

	var rejected *types.RegisterResponse
	_, err = session.WithTransaction(l.ctx, func(sc mongo.SessionContext) (interface{}, error) {
		rejected = nil
		response, applyErr := l.register(sc, req, ids)
		if applyErr != nil {
			return nil, applyErr
		}
		if response != nil {
			rejected = response
			return nil, errRegisterRejected
		}
		return nil, nil
	})
	if errors.Is(err, errRegisterRejected) && rejected != nil {
		return rejected, nil
	}
	if err != nil {
		if mongo.IsDuplicateKeyError(err) {
			// 并发注册时，另一个请求已经先完成初始化。
			return &types.RegisterResponse{Code: http.StatusBadRequest, Msg: "系统已完成初始化，添加账号请与系统管理员联系"}, nil
		}
		l.Errorf("注册根账号: %v", err)
		return &types.RegisterResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}

	// 事务提交后补绑根账号超管角色，避免首次初始化后根管理员登录全部 403
	if l.svcCtx.Enforcer != nil {
		if _, roleErr := l.svcCtx.Enforcer.AddRoleForUser(fmt.Sprintf("user_%s", ids.user.Hex()), fmt.Sprintf("role_%s", ids.role.Hex())); roleErr != nil {
			l.Errorf("绑定根账号超管角色失败: %v", roleErr)
			return &types.RegisterResponse{Code: http.StatusInternalServerError, Msg: "初始化超级管理员角色失败，请检查配置后重试"}, nil
		}
	}

	return &types.RegisterResponse{Code: http.StatusOK, Msg: "成功"}, nil
}

// register 在事务内执行；返回非 nil 响应表示业务拒绝。
func (l *RegisterLogic) register(ctx context.Context, req *types.RegisterRequest, ids registerIds) (*types.RegisterResponse, error) {
	// 1. 只允许在没有任何账号的全新系统上初始化
	count, err := l.svcCtx.UserModel.CountDocuments(ctx, bson.M{}, options.Count().SetLimit(1))
	if err != nil {
		return nil, fmt.Errorf("查询账号数量: %w", err)
	}
	if count > 0 {
		return &types.RegisterResponse{Code: http.StatusBadRequest, Msg: "系统已完成初始化，添加账号请与系统管理员联系"}, nil
	}

	now := time.Now().Unix()
	upsert := options.Replace().SetUpsert(true)

	// 2. 顶级部门（企业）：只写配置中指定的固定 ID，不影响其他部门
	department := model.Department{
		Id:        ids.department,
		Type:      20,
		SortId:    0,
		ParentId:  "",
		Name:      req.Company,
		CreatedAt: now,
		UpdatedAt: now,
	}
	if _, err = l.svcCtx.DepartmentModel.ReplaceOne(ctx, bson.M{"_id": ids.department}, &department, upsert); err != nil {
		return nil, fmt.Errorf("写入顶级部门: %w", err)
	}

	// 3. 企业信息
	company := model.Company{
		Id:        ids.company,
		Name:      req.Company,
		CreatedAt: now,
		UpdatedAt: now,
	}
	if _, err = l.svcCtx.CompanyModel.ReplaceOne(ctx, bson.M{"_id": ids.company}, &company, upsert); err != nil {
		return nil, fmt.Errorf("写入企业信息: %w", err)
	}

	// 4. 系统管理角色
	role := model.Role{
		Id:        ids.role,
		Name:      "系统管理",
		ParentId:  "",
		SortId:    0,
		Status:    "启用",
		Remark:    "拥有系统所有权限",
		CreatedAt: now,
		UpdatedAt: now,
	}
	if _, err = l.svcCtx.RoleModel.ReplaceOne(ctx, bson.M{"_id": ids.role}, &role, upsert); err != nil {
		return nil, fmt.Errorf("写入系统管理角色: %w", err)
	}

	// 5. 根账号：使用 InsertOne，并发注册时由主键唯一约束保证只有一个成功
	user := model.User{
		Id:             ids.user,
		Name:           req.Name,
		Password:       cryptx.PasswordEncrypt(l.svcCtx.Config.Salt, req.Password),
		Mobile:         req.Mobile,
		Email:          req.Email,
		Avatar:         l.svcCtx.Config.Avatar,
		DepartmentId:   l.svcCtx.Config.Ids.Department,
		DepartmentName: req.Company,
		Status:         "启用",
		CreatedAt:      now,
		UpdatedAt:      now,
	}
	if _, err = l.svcCtx.UserModel.InsertOne(ctx, &user); err != nil {
		return nil, fmt.Errorf("写入根账号: %w", err)
	}

	return nil, nil
}
