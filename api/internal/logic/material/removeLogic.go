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

type RemoveLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewRemoveLogic(ctx context.Context, svcCtx *svc.ServiceContext) *RemoveLogic {
	return &RemoveLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

var errMaterialRemoveRejected = errors.New("material remove rejected")

func (l *RemoveLogic) Remove(req *types.MaterialIdRequest) (resp *types.BaseResponse, err error) {
	resp = new(types.BaseResponse)

	matIDHex := strings.TrimSpace(req.Id)
	id, err := primitive.ObjectIDFromHex(matIDHex)
	if err != nil {
		l.Errorf("物料[%s]id转换: %v", req.Id, err)
		resp.Code = http.StatusBadRequest
		resp.Msg = "参数错误"
		return resp, nil
	}

	session, err := l.svcCtx.DBClient.StartSession()
	if err != nil {
		l.Errorf("删除物料创建事务失败: %v", err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "服务器内部错误"
		return resp, nil
	}
	defer session.EndSession(l.ctx)

	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())

	_, err = session.WithTransaction(l.ctx, func(sc mongo.SessionContext) (interface{}, error) {
		// 1. 校验物料是否被任何业务集合引用（拦截删除，防止破坏库存、单据、报价与首次交付链路）
		refChecks := []struct {
			col    *mongo.Collection
			filter bson.M
			label  string
		}{
			{l.svcCtx.InventoryModel, bson.M{"material_id": matIDHex}, "库存记录"},
			{l.svcCtx.InboundReceiptModel, bson.M{"materials.id": matIDHex}, "入库单"},
			{l.svcCtx.InboundReceiptReceiveModel, bson.M{"materials.id": matIDHex}, "批次入库记录"},
			{l.svcCtx.OutboundMaterialModel, bson.M{"material_id": matIDHex}, "出库单明细"},
			{l.svcCtx.MaterialQuoteModel, bson.M{"material_id": matIDHex}, "物料报价单"},
			{l.svcCtx.CustomerMaterialDeliveryModel, bson.M{"material_id": matIDHex}, "客户首次交付记录"},
			{l.svcCtx.PlanModel, bson.M{"material_id": matIDHex}, "作业计划"},
		}
		for _, check := range refChecks {
			if check.col == nil {
				continue
			}
			n, e := check.col.CountDocuments(sc, check.filter, options.Count().SetLimit(1))
			if e != nil {
				l.Errorf("校验物料[%s]%s引用失败: %v", matIDHex, check.label, e)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return nil, errMaterialRemoveRejected
			}
			if n > 0 {
				resp.Code = http.StatusBadRequest
				resp.Msg = "该物料已被" + check.label + "引用，不能删除"
				return nil, errMaterialRemoveRejected
			}
		}

		// 2. 删除物料
		singleRes := l.svcCtx.MaterialModel.FindOneAndDelete(sc, bson.M{"_id": id})
		switch singleRes.Err() {
		case nil:
		case mongo.ErrNoDocuments:
			resp.Code = http.StatusBadRequest
			resp.Msg = "物料不存在"
			return nil, errMaterialRemoveRejected
		default:
			l.Errorf("删除物料[%s]失败: %v", matIDHex, singleRes.Err())
			resp.Code = http.StatusInternalServerError
			resp.Msg = "服务器内部错误"
			return nil, errMaterialRemoveRejected
		}

		// 3. 删除物料历史价格（使用标准化后的 hex ID）
		if l.svcCtx.MaterialPriceModel != nil {
			if _, e := l.svcCtx.MaterialPriceModel.DeleteMany(sc, bson.M{"material": matIDHex}); e != nil {
				l.Errorf("删除物料[%s]价格失败: %v", matIDHex, e)
				resp.Code = http.StatusInternalServerError
				resp.Msg = "服务器内部错误"
				return nil, errMaterialRemoveRejected
			}
		}

		resp.Code = http.StatusOK
		resp.Msg = "成功"
		return nil, nil
	}, txnOpts)

	if errors.Is(err, errMaterialRemoveRejected) {
		return resp, nil
	}
	if err != nil {
		l.Errorf("删除物料[%s]事务提交失败: %v", matIDHex, err)
		resp.Code = http.StatusInternalServerError
		resp.Msg = "操作未确认完成，请刷新后重试"
		return resp, nil
	}
	return resp, nil
}
