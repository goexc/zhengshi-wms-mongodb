package outbound

import (
	"api/internal/svc"
	"api/internal/types"
	"api/model"
	"context"
	"errors"
	"net/http"
	"strings"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readconcern"
	"go.mongodb.org/mongo-driver/mongo/writeconcern"
)

var errOutboundMutationRejected = errors.New("outbound mutation rejected")

// runOutboundMutation keeps the order and its inventory/material changes in one
// transaction, including when a business validation rejects a partial mutation.
func runOutboundMutation(ctx context.Context, svcCtx *svc.ServiceContext, apply func(context.Context) (*types.BaseResponse, error)) (*types.BaseResponse, error) {
	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		logx.WithContext(ctx).Errorf("start outbound mutation: %v", err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "创建出库事务失败"}, nil
	}
	defer session.EndSession(ctx)
	txnOpts := options.Transaction().
		SetReadConcern(readconcern.Snapshot()).
		SetWriteConcern(writeconcern.Majority())
	var response *types.BaseResponse
	_, err = session.WithTransaction(ctx, func(sc mongo.SessionContext) (interface{}, error) {
		var applyErr error
		response, applyErr = apply(sc)
		if applyErr != nil {
			return nil, applyErr
		}
		if response == nil || response.Code != http.StatusOK {
			return nil, errOutboundMutationRejected
		}
		return nil, nil
	}, txnOpts)
	if errors.Is(err, errOutboundMutationRejected) && response != nil {
		return response, nil
	}
	if err != nil {
		logx.WithContext(ctx).Errorf("commit outbound mutation: %v", err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "出库操作未确认完成，请刷新单据后重试"}, nil
	}
	return response, nil
}

func outboundStateFilter(order model.OutboundOrder) bson.M {
	filter := outboundRevisionFilter(order.Id, order.RevisionNo)
	filter["status"] = order.Status
	return filter
}

func ctxActor(ctx context.Context) (string, string) {
	uid, _ := ctx.Value("uid").(string)
	name, _ := ctx.Value("name").(string)
	return strings.TrimSpace(uid), strings.TrimSpace(name)
}

// mergeNonEmptyAnnex merges incoming attachment keys with existing ones without
// dropping previously saved attachments when the caller submits an empty slice.
func mergeNonEmptyAnnex(existing string, incoming []string) string {
	seen := make(map[string]struct{})
	merged := make([]string, 0, len(incoming)+2)
	add := func(raw string) {
		v := strings.TrimSpace(raw)
		if v == "" {
			return
		}
		if _, exists := seen[v]; exists {
			return
		}
		seen[v] = struct{}{}
		merged = append(merged, v)
	}
	for _, item := range strings.Split(existing, ",") {
		add(item)
	}
	for _, item := range incoming {
		add(item)
	}
	return strings.Join(merged, ",")
}
