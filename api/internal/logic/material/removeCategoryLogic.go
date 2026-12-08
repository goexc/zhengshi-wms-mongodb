package material

import (
	"api/internal/svc"
	"api/internal/types"
	"context"
	"errors"
	"net/http"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readconcern"
	"go.mongodb.org/mongo-driver/mongo/writeconcern"
)

type RemoveCategoryLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewRemoveCategoryLogic(ctx context.Context, svcCtx *svc.ServiceContext) *RemoveCategoryLogic {
	return &RemoveCategoryLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

var errCategoryRemoveRejected = errors.New("material category remove rejected")

func (l *RemoveCategoryLogic) RemoveCategory(req *types.MaterialCategoryIdRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	catIDHex := strings.TrimSpace(req.Id)
	id, err := primitive.ObjectIDFromHex(catIDHex)
	if err != nil {
		l.Errorf("物料分类[%s]id转换: %v", req.Id, err)
		resp.Code = http.StatusBadRequest
		resp.Msg = "参数错误"
		return resp, nil
	}

	execute := func(execCtx context.Context) error {
		// 1. 校验是否存在子分类
		childCount, e := l.svcCtx.MaterialCategoryModel.CountDocuments(execCtx, bson.M{"parent_id": catIDHex}, options.Count().SetLimit(1))
		if e != nil {
			l.Errorf("校验物料分类[%s]子分类失败: %v", catIDHex, e)
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return errCategoryRemoveRejected
		}
		if childCount > 0 {
			resp.Code = http.StatusBadRequest
			resp.Msg = "该分类下存在子分类，请先删除或移出子分类"
			return errCategoryRemoveRejected
		}

		// 2. 校验是否被物料引用
		if l.svcCtx.MaterialModel != nil {
			matCount, e := l.svcCtx.MaterialModel.CountDocuments(execCtx, bson.M{"category_id": catIDHex}, options.Count().SetLimit(1))
			if e != nil {
				l.Errorf("校验物料分类[%s]物料引用失败: %v", catIDHex, e)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return errCategoryRemoveRejected
			}
			if matCount > 0 {
				resp.Code = http.StatusBadRequest
				resp.Msg = "该分类下存在物料，不能删除"
				return errCategoryRemoveRejected
			}
		}

		// 3. 删除物料分类
		singleRes := l.svcCtx.MaterialCategoryModel.FindOneAndDelete(execCtx, bson.M{"_id": id})
		switch singleRes.Err() {
		case nil:
			resp.Code = http.StatusOK
			resp.Msg = "成功"
			return nil
		case mongo.ErrNoDocuments:
			resp.Code = http.StatusBadRequest
			resp.Msg = "物料分类不存在"
			return errCategoryRemoveRejected
		default:
			l.Errorf("删除物料分类[%s]失败: %v", catIDHex, singleRes.Err())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return errCategoryRemoveRejected
		}
	}

	if l.svcCtx.DBClient == nil {
		_ = execute(l.ctx)
		return resp, nil
	}

	session, err := l.svcCtx.DBClient.StartSession()
	if err != nil {
		l.Errorf("删除物料分类创建事务失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer session.EndSession(l.ctx)

	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())
	_, err = session.WithTransaction(l.ctx, func(sc mongo.SessionContext) (interface{}, error) {
		return nil, execute(sc)
	}, txnOpts)
	if errors.Is(err, errCategoryRemoveRejected) {
		return resp, nil
	}
	if err != nil {
		l.Errorf("删除物料分类[%s]事务提交失败: %v", catIDHex, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "操作未确认完成，请刷新后重试"
		return resp, nil
	}
	return resp, nil
}
