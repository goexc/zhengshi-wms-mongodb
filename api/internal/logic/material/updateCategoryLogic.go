package material

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

type UpdateCategoryLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewUpdateCategoryLogic(ctx context.Context, svcCtx *svc.ServiceContext) *UpdateCategoryLogic {
	return &UpdateCategoryLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *UpdateCategoryLogic) UpdateCategory(req *types.MaterialCategoryRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	catIDHex := strings.TrimSpace(req.Id)
	id, err := primitive.ObjectIDFromHex(catIDHex)
	if err != nil {
		l.Errorf("物料分类[%s]id转换: %v", req.Id, err)
		resp.Code = http.StatusBadRequest
		resp.Msg = "参数错误"
		return resp, nil
	}

	name := strings.TrimSpace(req.Name)
	parentIDHex := strings.TrimSpace(req.ParentId)

	// 1. 确认目标分类存在
	var current model.MaterialCategory
	singleRes := l.svcCtx.MaterialCategoryModel.FindOne(l.ctx, bson.M{"_id": id})
	switch singleRes.Err() {
	case nil:
		if err = singleRes.Decode(&current); err != nil {
			l.Errorf("解析物料分类[%s]: %v", catIDHex, err)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return resp, nil
		}
	case mongo.ErrNoDocuments:
		resp.Code = http.StatusBadRequest
		resp.Msg = "物料分类不存在"
		return resp, nil
	default:
		l.Errorf("查询物料分类[%s]: %v", catIDHex, singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	// 2. 校验上级分类存在性及防环（严禁自引用或将父级设为自身的子孙节点）
	if parentIDHex != "" {
		if parentIDHex == catIDHex {
			resp.Code = http.StatusBadRequest
			resp.Msg = "上级分类不能选择当前分类自身"
			return resp, nil
		}
		if _, parseErr := primitive.ObjectIDFromHex(parentIDHex); parseErr != nil {
			resp.Code = http.StatusBadRequest
			resp.Msg = "上级分类参数错误"
			return resp, nil
		}

		visited := map[string]bool{catIDHex: true}
		cursorID := parentIDHex
		for cursorID != "" {
			if visited[cursorID] {
				resp.Code = http.StatusBadRequest
				resp.Msg = "不能将当前分类移动到其子分类下（禁止形成循环引用）"
				return resp, nil
			}
			visited[cursorID] = true

			oid, parseErr := primitive.ObjectIDFromHex(cursorID)
			if parseErr != nil {
				break
			}
			var ancestor model.MaterialCategory
			res := l.svcCtx.MaterialCategoryModel.FindOne(l.ctx, bson.M{"_id": oid})
			switch res.Err() {
			case nil:
				if decodeErr := res.Decode(&ancestor); decodeErr != nil {
					l.Errorf("解析上级物料分类[%s]: %v", cursorID, decodeErr)
					resp.Code = http.StatusInternalServerError
					resp.Msg = "服务器内部错误"
					return resp, nil
				}
				cursorID = strings.TrimSpace(ancestor.ParentId)
			case mongo.ErrNoDocuments:
				if cursorID == parentIDHex {
					resp.Code = http.StatusBadRequest
					resp.Msg = "上级物料分类不存在"
					return resp, nil
				}
				cursorID = ""
			default:
				l.Errorf("查询上级物料分类[%s]: %v", cursorID, res.Err())
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return resp, nil
			}
		}
	}

	// 3. 物料分类名称是否占用（查询 MaterialCategoryModel，修正此前误查 MaterialModel 的缺陷）
	filter := bson.M{
		"name": name,
		"_id":  bson.M{"$ne": id},
	}
	singleRes = l.svcCtx.MaterialCategoryModel.FindOne(l.ctx, filter)
	switch singleRes.Err() {
	case nil:
		resp.Msg = "物料分类名称已占用"
		resp.Code = http.StatusBadRequest
		return resp, nil
	case mongo.ErrNoDocuments:
	default:
		l.Errorf("查询重复物料分类: %v", singleRes.Err())
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	// 4. 更新物料分类信息
	now := time.Now().Unix()
	update := bson.M{
		"$set": bson.M{
			"parent_id":  parentIDHex,
			"sort_id":    req.SortId,
			"name":       name,
			"status":     strings.TrimSpace(req.Status),
			"remark":     strings.TrimSpace(req.Remark),
			"updated_at": now,
		},
	}
	_, err = l.svcCtx.MaterialCategoryModel.UpdateByID(l.ctx, id, &update)
	if err != nil {
		l.Errorf("更新物料分类[%s]: %v", catIDHex, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}

	// 5. 分类名称变更时同步更新关联物料的冗余 category_name
	if name != current.Name && l.svcCtx.MaterialModel != nil {
		if _, syncErr := l.svcCtx.MaterialModel.UpdateMany(
			l.ctx,
			bson.M{"category_id": catIDHex},
			bson.M{"$set": bson.M{"category_name": name, "updated_at": now}},
		); syncErr != nil {
			l.Errorf("同步物料分类名称[%s]失败: %v", catIDHex, syncErr)
		}
	}

	resp.Code = http.StatusOK
	resp.Msg = "成功"
	return resp, nil
}
