package delivery

import (
	"api/internal/svc"
	"api/model"
	taskCode "api/pkg/code"
	"context"
	"errors"
	"fmt"
	"sync"
	"time"

	"github.com/zeromicro/go-zero/core/logx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
)

const (
	rebuildTaskTimeout         = 30 * time.Minute
	rebuildLeaseTimeout        = 3 * time.Minute
	rebuildHeartbeatInterval   = 30 * time.Second
)

type rebuildTaskMessage struct {
	taskId primitive.ObjectID
	svcCtx *svc.ServiceContext
}

var (
	rebuildTaskQueue    = make(chan rebuildTaskMessage, 1)
	rebuildWorkerOnce   sync.Once
	rebuildTaskMu       sync.Mutex
	activeRebuildTaskId string

	rebuildWorkerCtxMu sync.Mutex
	rebuildWorkerCtx   context.Context
	rebuildWorkerStop  context.CancelFunc
	rebuildWorkerWG    sync.WaitGroup
)

// StopRebuildWorker gracefully cancels and waits for any running background rebuild task during server shutdown.
func StopRebuildWorker() {
	rebuildWorkerCtxMu.Lock()
	cancel := rebuildWorkerStop
	rebuildWorkerCtxMu.Unlock()
	if cancel != nil {
		cancel()
	}
	done := make(chan struct{})
	go func() {
		rebuildWorkerWG.Wait()
		close(done)
	}()
	select {
	case <-done:
	case <-time.After(4 * time.Second):
		logx.Errorf("等待客户新增物料重建后台任务退出超时")
	}
}

func getRebuildWorkerCtx() context.Context {
	rebuildWorkerCtxMu.Lock()
	defer rebuildWorkerCtxMu.Unlock()
	if rebuildWorkerCtx == nil {
		rebuildWorkerCtx, rebuildWorkerStop = context.WithCancel(context.Background())
	}
	return rebuildWorkerCtx
}

// EnqueueRebuildTask creates a rebuild task and sends it to the background worker.
// Uses MongoDB lease timestamps so multi-instance deployments neither duplicate nor kill each other's active tasks.
func EnqueueRebuildTask(ctx context.Context, svcCtx *svc.ServiceContext, creatorId, creatorName string) (model.MaterialDeliveryRebuildTask, bool, error) {
	startRebuildWorker()

	rebuildTaskMu.Lock()
	defer rebuildTaskMu.Unlock()

	if activeRebuildTaskId != "" {
		task, err := findRebuildTaskById(ctx, svcCtx, activeRebuildTaskId)
		if err != nil {
			if !errors.Is(err, mongo.ErrNoDocuments) {
				return model.MaterialDeliveryRebuildTask{}, false, err
			}
			activeRebuildTaskId = ""
		} else if task.Status == taskCode.MaterialDeliveryRebuildTaskStatusQueued || task.Status == taskCode.MaterialDeliveryRebuildTaskStatusRunning {
			return task, false, nil
		} else {
			activeRebuildTaskId = ""
		}
	}

	// 仅回收租约已过期的僵尸任务，避免误杀其他实例或刚入队的任务
	if err := markStaleRebuildTasks(ctx, svcCtx); err != nil {
		return model.MaterialDeliveryRebuildTask{}, false, err
	}

	// 检查数据库中是否存在其他实例正在执行的活跃任务（租约未过期）
	if existing, found, err := findActiveRebuildTask(ctx, svcCtx); err != nil {
		return model.MaterialDeliveryRebuildTask{}, false, err
	} else if found {
		return existing, false, nil
	}

	now := time.Now().Unix()
	task := model.MaterialDeliveryRebuildTask{
		Id:          primitive.NewObjectID(),
		Status:      taskCode.MaterialDeliveryRebuildTaskStatusQueued,
		Message:     "任务已进入后台队列",
		CreatorId:   creatorId,
		CreatorName: creatorName,
		CreatedAt:   now,
		UpdatedAt:   now,
	}
	if _, err := svcCtx.MaterialDeliveryRebuildTaskModel.InsertOne(ctx, &task); err != nil {
		return model.MaterialDeliveryRebuildTask{}, false, fmt.Errorf("创建客户新增物料重建任务失败:%w", err)
	}

	activeRebuildTaskId = task.Id.Hex()
	select {
	case rebuildTaskQueue <- rebuildTaskMessage{taskId: task.Id, svcCtx: svcCtx}:
		return task, true, nil
	default:
		activeRebuildTaskId = ""
		_ = updateRebuildTaskStatus(svcCtx, task.Id, taskCode.MaterialDeliveryRebuildTaskStatusFailed, 0, 0, "任务队列已满", "任务队列已满")
		task.Status = taskCode.MaterialDeliveryRebuildTaskStatusFailed
		task.Message = "任务队列已满"
		task.ErrorMessage = "任务队列已满"
		return task, false, fmt.Errorf("客户新增物料重建任务队列已满")
	}
}

// LatestRebuildTask returns the latest rebuild task.
func LatestRebuildTask(ctx context.Context, svcCtx *svc.ServiceContext) (model.MaterialDeliveryRebuildTask, error) {
	if err := markStaleRebuildTasks(ctx, svcCtx); err != nil {
		return model.MaterialDeliveryRebuildTask{}, err
	}

	var task model.MaterialDeliveryRebuildTask
	err := svcCtx.MaterialDeliveryRebuildTaskModel.FindOne(ctx, bson.M{}, options.FindOne().SetSort(bson.D{{Key: "created_at", Value: -1}})).Decode(&task)
	if err != nil {
		return model.MaterialDeliveryRebuildTask{}, err
	}
	return task, nil
}

// ListRebuildTasks returns rebuild tasks by status and pagination.
func ListRebuildTasks(ctx context.Context, svcCtx *svc.ServiceContext, status string, page, size int64) ([]model.MaterialDeliveryRebuildTask, int64, error) {
	if err := markStaleRebuildTasks(ctx, svcCtx); err != nil {
		return nil, 0, err
	}

	filter := bson.M{}
	if status != "" {
		filter["status"] = status
	}
	total, err := svcCtx.MaterialDeliveryRebuildTaskModel.CountDocuments(ctx, filter)
	if err != nil {
		return nil, 0, fmt.Errorf("统计客户新增物料重建任务失败:%w", err)
	}
	opts := options.Find().
		SetSort(bson.D{{Key: "created_at", Value: -1}}).
		SetSkip((page - 1) * size).
		SetLimit(size)
	cur, err := svcCtx.MaterialDeliveryRebuildTaskModel.Find(ctx, filter, opts)
	if err != nil {
		return nil, 0, fmt.Errorf("查询客户新增物料重建任务失败:%w", err)
	}
	defer cur.Close(ctx)

	var tasks []model.MaterialDeliveryRebuildTask
	if err = cur.All(ctx, &tasks); err != nil {
		return nil, 0, fmt.Errorf("解析客户新增物料重建任务失败:%w", err)
	}
	return tasks, total, nil
}

func startRebuildWorker() {
	rebuildWorkerOnce.Do(func() {
		parentCtx := getRebuildWorkerCtx()
		rebuildWorkerWG.Add(1)
		go func() {
			defer rebuildWorkerWG.Done()
			for {
				select {
				case <-parentCtx.Done():
					return
				case msg := <-rebuildTaskQueue:
					runRebuildTask(parentCtx, msg)
				}
			}
		}()
	})
}

func runRebuildTask(parentCtx context.Context, msg rebuildTaskMessage) {
	var lastOrderCount, lastDeliveryCount int64
	defer func() {
		if r := recover(); r != nil {
			logx.Errorf("客户新增物料重建任务[%s]发生 panic: %v", msg.taskId.Hex(), r)
			_ = updateRebuildTaskStatus(msg.svcCtx, msg.taskId, taskCode.MaterialDeliveryRebuildTaskStatusFailed, lastOrderCount, lastDeliveryCount, "任务执行异常中断", fmt.Sprintf("panic: %v", r))
		}
		rebuildTaskMu.Lock()
		if activeRebuildTaskId == msg.taskId.Hex() {
			activeRebuildTaskId = ""
		}
		rebuildTaskMu.Unlock()
	}()

	if err := updateRebuildTaskStatus(msg.svcCtx, msg.taskId, taskCode.MaterialDeliveryRebuildTaskStatusRunning, 0, 0, "任务正在执行", ""); err != nil {
		logx.Errorf("更新客户新增物料重建任务[%s]为执行中失败: %v", msg.taskId.Hex(), err)
	}

	ctx, cancel := context.WithTimeout(parentCtx, rebuildTaskTimeout)
	defer cancel()

	// 定时心跳续约 updated_at，防止长耗时任务被误判为过期中断
	heartbeatDone := make(chan struct{})
	go func() {
		ticker := time.NewTicker(rebuildHeartbeatInterval)
		defer ticker.Stop()
		for {
			select {
			case <-heartbeatDone:
				return
			case <-ctx.Done():
				return
			case <-ticker.C:
				_ = touchRebuildTaskHeartbeat(msg.svcCtx, msg.taskId)
			}
		}
	}()
	defer close(heartbeatDone)

	progress := func(orderCount, deliveryCount int) {
		lastOrderCount = int64(orderCount)
		lastDeliveryCount = int64(deliveryCount)
		if err := updateRebuildTaskProgress(msg.svcCtx, msg.taskId, lastOrderCount, lastDeliveryCount, "任务正在执行"); err != nil {
			logx.Errorf("更新客户新增物料重建任务[%s]进度失败: %v", msg.taskId.Hex(), err)
		}
	}
	orderCount, deliveryCount, err := RebuildCustomerMaterialDeliveries(ctx, msg.svcCtx, progress)
	lastOrderCount = int64(orderCount)
	lastDeliveryCount = int64(deliveryCount)
	if err != nil {
		if e := updateRebuildTaskStatus(msg.svcCtx, msg.taskId, taskCode.MaterialDeliveryRebuildTaskStatusFailed, lastOrderCount, lastDeliveryCount, "任务执行失败", err.Error()); e != nil {
			logx.Errorf("更新客户新增物料重建任务[%s]失败状态失败: %v", msg.taskId.Hex(), e)
		}
		logx.Errorf("客户新增物料重建任务[%s]执行失败: %v", msg.taskId.Hex(), err)
		return
	}

	message := fmt.Sprintf("任务执行成功，扫描出库单%d张，生成客户新增物料记录%d条", orderCount, deliveryCount)
	if err = updateRebuildTaskStatus(msg.svcCtx, msg.taskId, taskCode.MaterialDeliveryRebuildTaskStatusSuccess, lastOrderCount, lastDeliveryCount, message, ""); err != nil {
		logx.Errorf("更新客户新增物料重建任务[%s]成功状态失败: %v", msg.taskId.Hex(), err)
	}
}

func findRebuildTaskById(ctx context.Context, svcCtx *svc.ServiceContext, taskId string) (model.MaterialDeliveryRebuildTask, error) {
	id, err := primitive.ObjectIDFromHex(taskId)
	if err != nil {
		return model.MaterialDeliveryRebuildTask{}, err
	}
	var task model.MaterialDeliveryRebuildTask
	if err = svcCtx.MaterialDeliveryRebuildTaskModel.FindOne(ctx, bson.M{"_id": id}).Decode(&task); err != nil {
		return model.MaterialDeliveryRebuildTask{}, fmt.Errorf("查询客户新增物料重建任务[%s]失败:%w", taskId, err)
	}
	return task, nil
}

func findActiveRebuildTask(ctx context.Context, svcCtx *svc.ServiceContext) (model.MaterialDeliveryRebuildTask, bool, error) {
	cutoff := time.Now().Add(-rebuildLeaseTimeout).Unix()
	filter := bson.M{
		"status":     bson.M{"$in": []string{taskCode.MaterialDeliveryRebuildTaskStatusQueued, taskCode.MaterialDeliveryRebuildTaskStatusRunning}},
		"updated_at": bson.M{"$gt": cutoff},
	}
	var task model.MaterialDeliveryRebuildTask
	err := svcCtx.MaterialDeliveryRebuildTaskModel.FindOne(ctx, filter, options.FindOne().SetSort(bson.D{{Key: "created_at", Value: -1}})).Decode(&task)
	if errors.Is(err, mongo.ErrNoDocuments) {
		return model.MaterialDeliveryRebuildTask{}, false, nil
	}
	if err != nil {
		return model.MaterialDeliveryRebuildTask{}, false, fmt.Errorf("查询进行中的客户新增物料重建任务失败:%w", err)
	}
	return task, true, nil
}

// markStaleRebuildTasks only marks tasks whose lease heartbeat has expired so active tasks
// (including on sibling instances or concurrently enqueued) are never falsely killed.
func markStaleRebuildTasks(ctx context.Context, svcCtx *svc.ServiceContext) error {
	now := time.Now().Unix()
	cutoff := time.Now().Add(-rebuildLeaseTimeout).Unix()
	filter := bson.M{
		"status":     bson.M{"$in": []string{taskCode.MaterialDeliveryRebuildTaskStatusQueued, taskCode.MaterialDeliveryRebuildTaskStatusRunning}},
		"updated_at": bson.M{"$lte": cutoff},
	}
	update := bson.M{"$set": bson.M{
		"status":        taskCode.MaterialDeliveryRebuildTaskStatusFailed,
		"message":       "任务已中断",
		"error_message": "服务重启或任务心跳超时",
		"finished_at":   now,
		"updated_at":    now,
	}}
	if _, err := svcCtx.MaterialDeliveryRebuildTaskModel.UpdateMany(ctx, filter, update); err != nil {
		return fmt.Errorf("恢复过期客户新增物料重建任务状态失败:%w", err)
	}
	return nil
}

func touchRebuildTaskHeartbeat(svcCtx *svc.ServiceContext, taskId primitive.ObjectID) error {
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	_, err := svcCtx.MaterialDeliveryRebuildTaskModel.UpdateOne(
		ctx,
		bson.M{"_id": taskId, "status": taskCode.MaterialDeliveryRebuildTaskStatusRunning},
		bson.M{"$set": bson.M{"updated_at": time.Now().Unix()}},
	)
	return err
}

func updateRebuildTaskProgress(svcCtx *svc.ServiceContext, taskId primitive.ObjectID, orderCount, deliveryCount int64, message string) error {
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	update := bson.M{"$set": bson.M{
		"order_count":    orderCount,
		"delivery_count": deliveryCount,
		"message":        message,
		"updated_at":     time.Now().Unix(),
	}}
	_, err := svcCtx.MaterialDeliveryRebuildTaskModel.UpdateByID(ctx, taskId, update)
	return err
}

func updateRebuildTaskStatus(svcCtx *svc.ServiceContext, taskId primitive.ObjectID, status string, orderCount, deliveryCount int64, message, errorMessage string) error {
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()

	now := time.Now().Unix()
	set := bson.M{
		"status":         status,
		"order_count":    orderCount,
		"delivery_count": deliveryCount,
		"message":        message,
		"error_message":  errorMessage,
		"updated_at":     now,
	}
	switch status {
	case taskCode.MaterialDeliveryRebuildTaskStatusRunning:
		set["started_at"] = now
	case taskCode.MaterialDeliveryRebuildTaskStatusSuccess, taskCode.MaterialDeliveryRebuildTaskStatusFailed:
		set["finished_at"] = now
	}
	_, err := svcCtx.MaterialDeliveryRebuildTaskModel.UpdateByID(ctx, taskId, bson.M{"$set": set})
	if err != nil && err != mongo.ErrNoDocuments {
		return err
	}
	return err
}
