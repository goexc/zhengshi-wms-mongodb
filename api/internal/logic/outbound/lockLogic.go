package outbound

import (
	customerfinance "api/internal/logic/customer/finance"
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	financeCode "api/pkg/code"
	"context"
	"net/http"
	"strings"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
)

type LockLogic struct {
	logx.Logger
	ctx    context.Context
	svcCtx *svc.ServiceContext
}

func NewLockLogic(ctx context.Context, svcCtx *svc.ServiceContext) *LockLogic {
	return &LockLogic{Logger: logx.WithContext(ctx), ctx: ctx, svcCtx: svcCtx}
}

func (l *LockLogic) Lock(req *types.DocumentLockRequest) (*types.BaseResponse, error) {
	return runOutboundMutation(l.ctx, l.svcCtx, func(ctx context.Context) (*types.BaseResponse, error) {
		return NewLockLogic(ctx, l.svcCtx).lock(req)
	})
}

func (l *LockLogic) lock(req *types.DocumentLockRequest) (*types.BaseResponse, error) {
	action := strings.TrimSpace(req.Action)
	remark := strings.TrimSpace(req.Remark)
	if action == "unlock" && remark == "" {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "解锁必须填写原因"}, nil
	}
	flags, err := financeCode.NormalizeLockFlags(req.Flags)
	if err != nil {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: err.Error()}, nil
	}
	if action == "lock" && len(flags) == 0 {
		return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "请至少选择一种锁定标记"}, nil
	}

	now := time.Now().Unix()
	uid, uname := ctxActor(l.ctx)

	for _, rawID := range req.Ids {
		oid, e := primitive.ObjectIDFromHex(strings.TrimSpace(rawID))
		if e != nil || oid.IsZero() {
			return &types.BaseResponse{Code: http.StatusBadRequest, Msg: "出库单ID格式错误"}, nil
		}
		var order model.OutboundOrder
		if e = l.svcCtx.OutboundOrderModel.FindOne(l.ctx, bson.M{"_id": oid}).Decode(&order); e != nil {
			return &types.BaseResponse{Code: http.StatusNotFound, Msg: "部分出库单不存在"}, nil
		}

		nextFlags := []string{}
		logAction := financeCode.RevisionActionUnlock
		set := bson.M{"updated_at": now}
		if action == "lock" {
			logAction = financeCode.RevisionActionLock
			nextFlags, _ = financeCode.NormalizeLockFlags(append(append([]string(nil), order.LockFlags...), flags...))
			set["lock_flags"] = nextFlags
			set["locked_at"] = now
			set["locked_by"] = uname
			set["lock_remark"] = remark
		} else {
			if len(flags) == 0 {
				nextFlags = []string{}
			} else {
				remove := make(map[string]bool, len(flags))
				for _, f := range flags {
					remove[f] = true
				}
				for _, f := range order.LockFlags {
					if !remove[f] {
						nextFlags = append(nextFlags, f)
					}
				}
			}
			set["lock_flags"] = nextFlags
			if len(nextFlags) == 0 {
				set["locked_at"] = int64(0)
				set["locked_by"] = ""
				set["lock_remark"] = ""
			}
		}

		if _, e = l.svcCtx.OutboundOrderModel.UpdateByID(l.ctx, oid, bson.M{"$set": set}); e != nil {
			return nil, e
		}
		if e = customerfinance.WriteRevisionLog(l.ctx, l.svcCtx, model.OrderRevisionLog{
			DocType:      financeCode.RevisionDocOutbound,
			DocId:        order.Id.Hex(),
			DocCode:      order.Code,
			Action:       logAction,
			RevisionNo:   order.RevisionNo,
			Reason:       remark,
			Before:       bson.M{"lock_flags": order.LockFlags},
			After:        bson.M{"lock_flags": nextFlags},
			Operator:     uid,
			OperatorName: uname,
			CreatedAt:    now,
		}); e != nil {
			return nil, e
		}
	}

	return &types.BaseResponse{Code: http.StatusOK, Msg: "成功"}, nil
}
