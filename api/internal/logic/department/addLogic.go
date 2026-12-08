package department

import (
	"api/model"
	"context"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"net/http"
	"strings"
	"time"

	"api/internal/svc"
	"api/internal/types"

	"github.com/zeromicro/go-zero/core/logx"
)

type AddLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewAddLogic(ctx context.Context, svcCtx *svc.ServiceContext) *AddLogic {
	return &AddLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *AddLogic) Add(req *types.DepartmentRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	//1.上级部门是否存在
	var parentId primitive.ObjectID
	if strings.TrimSpace(req.ParentId) != "" {
		var idErr error
		parentId, idErr = primitive.ObjectIDFromHex(strings.TrimSpace(req.ParentId))
		if idErr != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "上级部门参数错误"
			return resp, nil
		}
		var filter = bson.M{"_id": parentId}
		parentRes := l.svcCtx.DepartmentModel.FindOne(l.ctx, filter)
		switch parentRes.Err() {
		case nil: //上级部门存在
			var parent model.Department
			err = parentRes.Decode(&parent)
		case mongo.ErrNoDocuments: //上级部门不存在
			resp.Code = http.StatusBadRequest
			resp.Msg = "上级部门不存在"
			return resp, nil
		default:
			l.Errorf("查询上级部门[%s]: %v", req.ParentId, parentRes.Err())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务内部错误"
			return resp, nil
		}
	}

	//2.查询部门是否重复：name、code
	var ds = make([]model.Department, 0)
	var filter = bson.M{
		"$or": []bson.M{
			{"name": strings.TrimSpace(req.Name)},
			{"code": strings.TrimSpace(req.Code)},
		},
	}

	cur, err := l.svcCtx.DepartmentModel.Find(l.ctx, filter)
	if err != nil {
		l.Errorf("[Error]查询上级部门[%s]的下级:%s", req.ParentId, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}
	defer cur.Close(l.ctx)

	if err = cur.All(l.ctx, &ds); err != nil {
		l.Errorf("[Error]解析同级部门:%s", err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	for _, d := range ds {
		if d.Name == strings.TrimSpace(req.Name) {
			resp.Code = http.StatusBadRequest
			resp.Msg = "部门名称重复"
			return resp, nil
		}

		if d.Code == strings.TrimSpace(req.Code) {
			resp.Code = http.StatusBadRequest
			resp.Msg = "部门编码重复"
			return resp, nil
		}
	}

	//3.部门入库
	department := bson.M{
		"sort_id":    req.SortId,
		"parent_id":  req.ParentId,
		"name":       req.Name,
		"code":       req.Code,
		"remark":     req.Remark,
		"created_at": time.Now().Unix(),
		"updated_at": time.Now().Unix(),
	}
	_, err = l.svcCtx.DepartmentModel.InsertOne(l.ctx, &department)
	if err != nil {
		l.Errorf("[Error]部门[%s]入库:%s", req.Name, err.Error())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务内部错误"
		return resp, nil
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
