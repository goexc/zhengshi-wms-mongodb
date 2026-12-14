package svc

import (
	"context"
	"errors"
	"time"

	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/readpref"
)

const readinessProbeTimeout = 2 * time.Second

// CheckReadiness verifies critical downstream dependencies (MongoDB primary and Redis cache)
// within a short bounded timeout for /readyz probes.
func CheckReadiness(ctx context.Context, svcCtx *ServiceContext) (bool, map[string]string) {
	checks := map[string]string{
		"mongodb": "ok",
		"redis":   "ok",
	}
	if svcCtx == nil {
		checks["mongodb"] = "uninitialized"
		checks["redis"] = "uninitialized"
		return false, checks
	}

	probeCtx, cancel := context.WithTimeout(ctx, readinessProbeTimeout)
	defer cancel()

	ready := true
	if svcCtx.DBClient == nil {
		checks["mongodb"] = "uninitialized"
		ready = false
	} else if err := svcCtx.DBClient.Ping(probeCtx, readpref.Primary()); err != nil {
		checks["mongodb"] = "down"
		ready = false
	}

	if svcCtx.Cache != nil {
		var dummy string
		err := svcCtx.Cache.GetCtx(probeCtx, "wms:healthz:probe", &dummy)
		if err != nil && !errors.Is(err, mongo.ErrNoDocuments) {
			checks["redis"] = "down"
			ready = false
		}
	} else {
		checks["redis"] = "uninitialized"
		ready = false
	}

	return ready, checks
}
