package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"context"
	"net/http"

	"github.com/zeromicro/go-zero/core/logx"
)

type RemovePreviewLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewRemovePreviewLogic(ctx context.Context, svcCtx *svc.ServiceContext) *RemovePreviewLogic {
	return &RemovePreviewLogic{
		Logger: logx.WithContext(ctx),
		ctx:    ctx,
		svcCtx: svcCtx,
	}
}

func (l *RemovePreviewLogic) RemovePreview(req *types.InboundReceiptIdRequest) (*types.InboundRemovePreviewResponse, error) {
	plan, status, msg, err := buildInboundRemovalPlan(l.ctx, l.svcCtx, req.Id)
	if err != nil {
		l.Errorf("生成入库单删除预览[%s]失败: %v", req.Id, err)
		return &types.InboundRemovePreviewResponse{Code: http.StatusInternalServerError, Msg: "服务器内部错误"}, nil
	}
	if status != http.StatusOK {
		return &types.InboundRemovePreviewResponse{Code: status, Msg: msg}, nil
	}
	return &types.InboundRemovePreviewResponse{
		Code: http.StatusOK,
		Msg:  "成功",
		Data: plan.Preview,
	}, nil
}
