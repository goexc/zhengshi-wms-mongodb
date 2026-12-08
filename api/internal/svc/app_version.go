package svc

import (
	"context"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

// EnsureAppVersionIndexes creates indexes for app_version collection.
func EnsureAppVersionIndexes(ctx context.Context, s *ServiceContext) error {
	indexes := []mongo.IndexModel{
		{
			Keys: bson.D{
				{Key: "app_id", Value: 1},
				{Key: "platform", Value: 1},
				{Key: "version_code", Value: 1},
			},
			Options: options.Index().
				SetUnique(true).
				SetName("uniq_app_version_platform_code").
				SetPartialFilterExpression(bson.M{"deleted_at": 0}),
		},
		{
			Keys: bson.D{
				{Key: "app_id", Value: 1},
				{Key: "platform", Value: 1},
				{Key: "status", Value: 1},
				{Key: "version_code", Value: -1},
			},
			Options: options.Index().
				SetName("idx_app_version_status_code"),
		},
	}
	_, err := s.AppVersionModel.Indexes().CreateMany(ctx, indexes)
	return err
}
