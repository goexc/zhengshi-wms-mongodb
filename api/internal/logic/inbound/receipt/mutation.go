package receipt

import (
	"api/internal/svc"
	"api/internal/types"
	"context"
	"errors"
	"net/http"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readconcern"
	"go.mongodb.org/mongo-driver/mongo/writeconcern"
)

var errInboundMutationRejected = errors.New("inbound mutation rejected")

func runInboundMutation(ctx context.Context, svcCtx *svc.ServiceContext, apply func(context.Context) (*types.BaseResponse, error)) (*types.BaseResponse, error) {
	session, err := svcCtx.DBClient.StartSession()
	if err != nil {
		logx.WithContext(ctx).Errorf("start inbound mutation: %v", err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "创建入库事务失败"}, nil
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
			return nil, errInboundMutationRejected
		}
		return nil, nil
	}, txnOpts)
	if errors.Is(err, errInboundMutationRejected) && response != nil {
		return response, nil
	}
	if err != nil {
		logx.WithContext(ctx).Errorf("commit inbound mutation: %v", err)
		return &types.BaseResponse{Code: http.StatusInternalServerError, Msg: "入库操作未确认完成，请刷新单据后重试"}, nil
	}
	return response, nil
}

func inboundStateFilter(id primitive.ObjectID, status string, revisionNo int64) bson.M {
	filter := bson.M{
		"_id":    id,
		"status": status,
	}
	if revisionNo == 0 {
		filter["$or"] = bson.A{
			bson.M{"revision_no": 0},
			bson.M{"revision_no": bson.M{"$exists": false}},
		}
	} else {
		filter["revision_no"] = revisionNo
	}
	return filter
}
