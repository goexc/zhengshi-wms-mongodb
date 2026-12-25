package svc

import (
	"api/internal/config"
	"api/model"
	"context"
	"fmt"
	"github.com/casbin/casbin/v2"
	redisadapter "github.com/casbin/redis-adapter/v3"
	redigo "github.com/gomodule/redigo/redis"
	"github.com/tencentyun/cos-go-sdk-v5"
	"github.com/zeromicro/go-zero/core/logx"
	"github.com/zeromicro/go-zero/core/stores/cache"
	"github.com/zeromicro/go-zero/core/syncx"
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
	"go.mongodb.org/mongo-driver/mongo/options"
	"go.mongodb.org/mongo-driver/mongo/readpref"
	"net/http"
	"net/url"
	"time"
)

type ServiceContext struct {
	Config                           config.Config
	Cache                            cache.Cache
	Enforcer                         *casbin.SyncedEnforcer
	Cos                              *cos.Client
	DBClient                         *mongo.Client
	SystemInitModel                  *mongo.Collection
	ImageModel                       *mongo.Collection
	CompanyModel                     *mongo.Collection
	OperatingEntityModel             *mongo.Collection //经营主体
	UserModel                        *mongo.Collection
	ApiModel                         *mongo.Collection
	MenuModel                        *mongo.Collection
	DepartmentModel                  *mongo.Collection
	RoleModel                        *mongo.Collection
	RoleMenuModel                    *mongo.Collection
	CarrierModel                     *mongo.Collection
	SupplierModel                    *mongo.Collection
	CustomerModel                    *mongo.Collection
	MaterialModel                    *mongo.Collection //物料表
	MaterialPriceModel               *mongo.Collection //物料价格表
	CustomerMaterialDeliveryModel    *mongo.Collection //客户物料首次交付表
	MaterialDeliveryRebuildTaskModel *mongo.Collection //客户新增物料重建任务表
	MaterialQuoteModel               *mongo.Collection //物料报价单表
	InboundReceiptModel              *mongo.Collection //入库单
	OutboundOrderModel               *mongo.Collection //出库单
	InboundReceiptReceiveModel       *mongo.Collection //入库单批次入库记录
	CustomerTransactionModel         *mongo.Collection //客户流水
	CustomerAcceptanceModel          *mongo.Collection //客户承兑
	CustomerInvoiceModel             *mongo.Collection //销售开票
	SupplierInvoiceModel             *mongo.Collection //进项发票
	InvoiceOpeningBalanceModel       *mongo.Collection //发票期初差额
	OrderRevisionLogModel            *mongo.Collection //单据修正与锁定审计日志
	SupplierTransactionModel         *mongo.Collection //供应商流水
	CarrierTransactionModel          *mongo.Collection //承运商流水
	InventoryModel                   *mongo.Collection //库存
	OutboundMaterialModel            *mongo.Collection //出库单批次出库记录
	PlanModel                        *mongo.Collection //计划
	AppVersionModel                  *mongo.Collection //移动端版本发布
}

func NewServiceContext(c config.Config) *ServiceContext {
	return NewServiceContextWithOptions(c, false)
}

// NewMongoOnlyServiceContext 仅初始化 MongoDB 连接与集合句柄，不连接 Redis/Casbin/COS，
// 也不执行启动索引或权限目录迁移，专供离线/维护类 CLI 工具（如历史 AUTO_IN_ 修剪与回滚）使用。
func NewMongoOnlyServiceContext(c config.Config) *ServiceContext {
	mongodbClient := InitMongoDB(c)
	db := mongodbClient.Database(c.MongoDB.Database)

	return &ServiceContext{
		Config:                           c,
		DBClient:                         mongodbClient,
		SystemInitModel:                  db.Collection("system_init"),
		ImageModel:                       db.Collection("image"),
		CompanyModel:                     db.Collection("company"),
		OperatingEntityModel:             db.Collection("operating_entity"),
		UserModel:                        db.Collection("user"),
		ApiModel:                         db.Collection("api"),
		MenuModel:                        db.Collection("menu"),
		DepartmentModel:                  db.Collection("department"),
		RoleModel:                        db.Collection("role"),
		RoleMenuModel:                    db.Collection("role_menu"),
		SupplierModel:                    db.Collection("supplier"),
		CustomerModel:                    db.Collection("customer"),
		CarrierModel:                     db.Collection("carrier"),
		MaterialModel:                    db.Collection("material"),
		MaterialPriceModel:               db.Collection("material_price"),
		CustomerMaterialDeliveryModel:    db.Collection("customer_material_delivery"),
		MaterialDeliveryRebuildTaskModel: db.Collection("material_delivery_rebuild_task"),
		MaterialQuoteModel:               db.Collection("material_quote"),
		InboundReceiptModel:              db.Collection("inbound_receipt"),
		OutboundOrderModel:               db.Collection("outbound_order"),
		InboundReceiptReceiveModel:       db.Collection("inbound_receipt_receive"),
		CustomerTransactionModel:         db.Collection("customer_transaction"),
		CustomerAcceptanceModel:          db.Collection("customer_acceptance"),
		CustomerInvoiceModel:             db.Collection("customer_invoice"),
		SupplierInvoiceModel:             db.Collection("supplier_invoice"),
		InvoiceOpeningBalanceModel:       db.Collection("invoice_opening_balance"),
		OrderRevisionLogModel:            db.Collection("order_revision_log"),
		SupplierTransactionModel:         db.Collection("supplier_transaction"),
		CarrierTransactionModel:          db.Collection("carrier_transaction"),
		InventoryModel:                   db.Collection("inventory"),
		OutboundMaterialModel:            db.Collection("outbound_material"),
		PlanModel:                        db.Collection("plan"),
		AppVersionModel:                  db.Collection("app_version"),
	}
}

func NewServiceContextWithOptions(c config.Config, skipInitIndexes bool) *ServiceContext {
	//1.MongoDB初始化
	mongodbClient := InitMongoDB(c)
	db := mongodbClient.Database(c.MongoDB.Database)

	ctx := &ServiceContext{
		Config:                           c,
		Cache:                            cache.New([]cache.NodeConf{c.CacheRedis}, syncx.NewSingleFlight(), cache.NewStat(""), mongo.ErrNoDocuments),
		Enforcer:                         InitCasbin(c),
		Cos:                              InitCos(c),
		DBClient:                         mongodbClient,
		SystemInitModel:                  db.Collection("system_init"),
		ImageModel:                       db.Collection("image"),
		CompanyModel:                     db.Collection("company"),
		OperatingEntityModel:             db.Collection("operating_entity"),
		UserModel:                        db.Collection("user"),
		ApiModel:                         db.Collection("api"),
		MenuModel:                        db.Collection("menu"),
		DepartmentModel:                  db.Collection("department"),
		RoleModel:                        db.Collection("role"),
		RoleMenuModel:                    db.Collection("role_menu"),
		SupplierModel:                    db.Collection("supplier"),
		CustomerModel:                    db.Collection("customer"),
		CarrierModel:                     db.Collection("carrier"),
		MaterialModel:                    db.Collection("material"),                       //物料表
		MaterialPriceModel:               db.Collection("material_price"),                 //物料价格表
		CustomerMaterialDeliveryModel:    db.Collection("customer_material_delivery"),     //客户物料首次交付表
		MaterialDeliveryRebuildTaskModel: db.Collection("material_delivery_rebuild_task"), //客户新增物料重建任务表
		MaterialQuoteModel:               db.Collection("material_quote"),                 //物料报价单表
		InboundReceiptModel:              db.Collection("inbound_receipt"),                //入库单
		OutboundOrderModel:               db.Collection("outbound_order"),                 //出库单
		InboundReceiptReceiveModel:       db.Collection("inbound_receipt_receive"),        //入库单批次入库记录
		CustomerTransactionModel:         db.Collection("customer_transaction"),           //客户流水
		CustomerAcceptanceModel:          db.Collection("customer_acceptance"),
		CustomerInvoiceModel:             db.Collection("customer_invoice"),
		SupplierInvoiceModel:             db.Collection("supplier_invoice"),
		InvoiceOpeningBalanceModel:       db.Collection("invoice_opening_balance"),
		OrderRevisionLogModel:            db.Collection("order_revision_log"),
		SupplierTransactionModel:         db.Collection("supplier_transaction"), //供应商流水
		CarrierTransactionModel:          db.Collection("carrier_transaction"),  //承运商流水
		InventoryModel:                   db.Collection("inventory"),            //库存
		OutboundMaterialModel:            db.Collection("outbound_material"),    //出库单物料
		PlanModel:                        db.Collection("plan"),                 //计划
		AppVersionModel:                  db.Collection("app_version"),          //移动端版本发布
	}

	if skipInitIndexes {
		return ctx
	}

	//2.角色表添加索引
	var indexModel = mongo.IndexModel{
		Keys:    bson.M{"name": 1}, // 指定要索引的字段和排序顺序
		Options: nil,
	}
	var indexOpt = options.CreateIndexes().SetMaxTime(5 * time.Second)
	_, err := ctx.RoleModel.Indexes().CreateOne(context.Background(), indexModel, indexOpt)
	if err != nil {
		panic(fmt.Sprintf("[Error]创建角色索引:%s", err.Error()))
	}

	uniqueCodeOpt := options.Index().SetUnique(true)
	_, err = ctx.OutboundOrderModel.Indexes().CreateOne(context.Background(), mongo.IndexModel{
		Keys:    bson.M{"code": 1},
		Options: uniqueCodeOpt.SetName("uniq_outbound_order_code"),
	}, indexOpt)
	if err != nil {
		panic(fmt.Sprintf("[Error]创建出库单号唯一索引:%s", err.Error()))
	}
	outboundIndexes := []mongo.IndexModel{
		{
			Keys: bson.D{{"receipt_time", -1}, {"_id", -1}},
			Options: options.Index().
				SetName("idx_outbound_order_receipt_time_id").
				SetBackground(true),
		},
		{
			Keys: bson.D{{"status", 1}, {"type_code", 1}, {"departure_time", 1}, {"code", 1}},
			Options: options.Index().
				SetName("idx_outbound_order_delivery_type_code_time").
				SetBackground(true),
		},
		{
			Keys: bson.D{{"status", 1}, {"type", 1}, {"departure_time", 1}, {"code", 1}},
			Options: options.Index().
				SetName("idx_outbound_order_delivery_type_time").
				SetBackground(true),
		},
		{
			Keys: bson.D{{"status", 1}, {"finance_status", 1}, {"receipt_time", -1}, {"_id", -1}},
			Options: options.Index().
				SetName("idx_outbound_order_status_finance_time").
				SetBackground(true),
		},
	}
	largeIndexOpt := options.CreateIndexes().SetMaxTime(60 * time.Second)
	if _, err = ctx.OutboundOrderModel.Indexes().CreateMany(context.Background(), outboundIndexes, largeIndexOpt); err != nil {
		panic(fmt.Sprintf("[Error]创建出库单交付查询索引:%s", err.Error()))
	}
	outboundMaterialIndexes := []mongo.IndexModel{
		{
			Keys: bson.D{{"material_id", 1}, {"order_code", 1}},
			Options: options.Index().
				SetName("idx_outbound_material_material_order").
				SetBackground(true),
		},
		{
			Keys: bson.D{{"order_code", 1}, {"material_id", 1}},
			Options: options.Index().
				SetName("idx_outbound_material_order_material").
				SetBackground(true),
		},
		{
			Keys: bson.D{{"model", 1}, {"order_code", 1}},
			Options: options.Index().
				SetName("idx_outbound_material_model_order").
				SetBackground(true),
		},
		{
			Keys: bson.D{{"price", 1}, {"order_code", 1}},
			Options: options.Index().
				SetName("idx_outbound_material_price_order").
				SetBackground(true),
		},
		{
			Keys: bson.D{{"model", 1}, {"price", 1}, {"order_code", 1}},
			Options: options.Index().
				SetName("idx_outbound_material_model_price_order").
				SetBackground(true),
		},
	}
	_, err = ctx.OutboundMaterialModel.Indexes().CreateMany(context.Background(), outboundMaterialIndexes, largeIndexOpt)
	if err != nil {
		panic(fmt.Sprintf("[Error]创建出库单物料索引:%s", err.Error()))
	}
	_, err = ctx.InboundReceiptModel.Indexes().CreateOne(context.Background(), mongo.IndexModel{
		Keys:    bson.M{"code": 1},
		Options: options.Index().SetUnique(true).SetName("uniq_inbound_receipt_code"),
	}, indexOpt)
	if err != nil {
		panic(fmt.Sprintf("[Error]创建入库单号唯一索引:%s", err.Error()))
	}

	// 客户财务相关索引只使用 ASCII code、布尔值、ObjectId 或 hash。
	// 旧数据缺少 is_deleted 时不会进入这些唯一索引，迁移完成后再补齐即可。
	customerIndexes := []mongo.IndexModel{
		{
			Keys: bson.M{"code": 1},
			Options: options.Index().
				SetUnique(true).
				SetName("uniq_customer_code_active").
				SetPartialFilterExpression(bson.M{"is_deleted": false}),
		},
		{
			Keys: bson.M{"unified_social_credit_identifier": 1},
			Options: options.Index().
				SetUnique(true).
				SetName("uniq_customer_usci_active").
				SetPartialFilterExpression(bson.M{"is_deleted": false}),
		},
		{
			Keys: bson.M{"name_fingerprint": 1},
			Options: options.Index().
				SetUnique(true).
				SetName("uniq_customer_name_fingerprint_active").
				SetPartialFilterExpression(bson.M{"is_deleted": false}),
		},
	}
	if _, err = ctx.CustomerModel.Indexes().CreateMany(context.Background(), customerIndexes, indexOpt); err != nil {
		panic(fmt.Sprintf("[Error]创建客户唯一索引:%s", err.Error()))
	}

	transactionIndexes := []mongo.IndexModel{
		{
			Keys:    bson.M{"source_id": 1},
			Options: options.Index().SetName("idx_customer_transaction_source_id"),
		},
		{
			Keys:    bson.M{"order_code": 1},
			Options: options.Index().SetName("idx_customer_transaction_order_code"),
		},
		{
			Keys:    bson.M{"source_code": 1},
			Options: options.Index().SetName("idx_customer_transaction_source_code"),
		},
		{
			Keys: bson.M{"idempotency_key": 1},
			Options: options.Index().
				SetUnique(true).
				SetName("uniq_customer_transaction_idempotency").
				SetPartialFilterExpression(bson.M{"idempotency_key": bson.M{"$exists": true}}),
		},
		{
			Keys: bson.D{{"customer_id", 1}, {"status", 1}, {"time", -1}},
			Options: options.Index().
				SetName("idx_customer_transaction_customer_status_time"),
		},
		{
			Keys: bson.D{{"source_type", 1}, {"source_id", 1}, {"transaction_type", 1}},
			Options: options.Index().
				SetName("idx_customer_transaction_source"),
		},
		{
			Keys: bson.D{{"source_type", 1}, {"source_id", 1}, {"transaction_type", 1}, {"status", 1}},
			Options: options.Index().
				SetName("idx_customer_transaction_source_status"),
		},
		{
			Keys: bson.D{{"customer_id", 1}, {"transaction_type", 1}, {"status", 1}},
			Options: options.Index().
				SetName("idx_customer_transaction_customer_type_status"),
		},
	}
	if _, err = ctx.CustomerTransactionModel.Indexes().CreateMany(context.Background(), transactionIndexes, largeIndexOpt); err != nil {
		panic(fmt.Sprintf("[Error]创建客户流水索引:%s", err.Error()))
	}

	_, err = ctx.InboundReceiptReceiveModel.Indexes().CreateOne(context.Background(), mongo.IndexModel{
		Keys: bson.M{"idempotency_key": 1},
		Options: options.Index().
			SetUnique(true).
			SetName("uniq_inbound_receive_idempotency").
			SetPartialFilterExpression(bson.M{"idempotency_key": bson.M{"$exists": true}}),
	}, indexOpt)
	if err != nil {
		panic(fmt.Sprintf("[Error]创建批次入库幂等索引:%s", err.Error()))
	}

	customerMaterialDeliveryIndexes := []mongo.IndexModel{
		{
			Keys:    bson.D{{"first_delivery_order_code", 1}},
			Options: options.Index().SetName("idx_customer_material_delivery_first_order"),
		},
		{
			Keys: bson.D{{"customer_id", 1}, {"material_id", 1}},
			Options: options.Index().
				SetUnique(true).
				SetName("uniq_customer_material_delivery"),
		},
		{
			Keys: bson.D{{"customer_id", 1}, {"first_delivery_time", -1}},
			Options: options.Index().
				SetName("idx_customer_material_delivery_time"),
		},
		{
			Keys: bson.D{{"customer_id", 1}, {"quote_status", 1}, {"first_delivery_time", -1}},
			Options: options.Index().
				SetName("idx_customer_material_delivery_quote_status"),
		},
	}
	if _, err = ctx.CustomerMaterialDeliveryModel.Indexes().CreateMany(context.Background(), customerMaterialDeliveryIndexes, largeIndexOpt); err != nil {
		panic(fmt.Sprintf("[Error]创建客户物料首次交付索引:%s", err.Error()))
	}

	materialDeliveryRebuildTaskIndexes := []mongo.IndexModel{
		{
			Keys: bson.D{{"status", 1}, {"created_at", -1}},
			Options: options.Index().
				SetName("idx_material_delivery_rebuild_task_status_created"),
		},
		{
			Keys: bson.D{{"created_at", -1}},
			Options: options.Index().
				SetName("idx_material_delivery_rebuild_task_created"),
		},
	}
	if _, err = ctx.MaterialDeliveryRebuildTaskModel.Indexes().CreateMany(context.Background(), materialDeliveryRebuildTaskIndexes, indexOpt); err != nil {
		panic(fmt.Sprintf("[Error]创建客户新增物料重建任务索引:%s", err.Error()))
	}

	materialQuoteIndexes := []mongo.IndexModel{
		{
			Keys:    bson.D{{"source_order_id", 1}},
			Options: options.Index().SetName("idx_material_quote_source_order_id"),
		},
		{
			Keys:    bson.M{"source_order_code": 1},
			Options: options.Index().SetName("idx_material_quote_source_order"),
		},
		{
			Keys: bson.M{"quote_no": 1},
			Options: options.Index().
				SetUnique(true).
				SetName("uniq_material_quote_no"),
		},
		{
			Keys: bson.D{{"customer_id", 1}, {"material_id", 1}, {"created_at", -1}},
			Options: options.Index().
				SetName("idx_material_quote_customer_material"),
		},
		{
			Keys: bson.D{{"delivery_id", 1}, {"created_at", -1}},
			Options: options.Index().
				SetName("idx_material_quote_delivery"),
		},
		{
			Keys: bson.D{{"status", 1}, {"created_at", -1}},
			Options: options.Index().
				SetName("idx_material_quote_status"),
		},
		{
			Keys: bson.D{{"source_valid", 1}, {"created_at", -1}},
			Options: options.Index().
				SetName("idx_material_quote_source_valid"),
		},
	}
	if _, err = ctx.MaterialQuoteModel.Indexes().CreateMany(context.Background(), materialQuoteIndexes, largeIndexOpt); err != nil {
		panic(fmt.Sprintf("[Error]创建物料报价单索引:%s", err.Error()))
	}

	materialPriceIndexes := []mongo.IndexModel{
		{
			Keys: bson.D{{"material", 1}, {"customer_id", 1}, {"source_valid", 1}, {"created_at", -1}},
			Options: options.Index().
				SetName("idx_material_price_material_customer_valid"),
		},
		{
			Keys: bson.D{{"source_quote_id", 1}},
			Options: options.Index().
				SetName("idx_material_price_source_quote"),
		},
		{
			Keys: bson.D{{"source_delivery_id", 1}},
			Options: options.Index().
				SetName("idx_material_price_source_delivery"),
		},
	}
	if _, err = ctx.MaterialPriceModel.Indexes().CreateMany(context.Background(), materialPriceIndexes, indexOpt); err != nil {
		panic(fmt.Sprintf("[Error]创建物料价格索引:%s", err.Error()))
	}

	//3.系统初始化步骤
	SystemInit(ctx)
	if err = EnsureCustomerDocumentIndexes(context.Background(), ctx); err != nil {
		panic(fmt.Sprintf("[Error]创建客户承兑和开票索引:%s", err.Error()))
	}
	if err = EnsureFinanceCatalog(ctx); err != nil {
		panic(fmt.Sprintf("[Error]初始化客户财务目录:%s", err.Error()))
	}
	if err = EnsureAppVersionIndexes(context.Background(), ctx); err != nil {
		panic(fmt.Sprintf("[Error]创建移动端版本索引:%s", err.Error()))
	}
	if err = EnsureAppVersionCatalog(ctx); err != nil {
		panic(fmt.Sprintf("[Error]初始化移动端版本菜单与接口目录:%s", err.Error()))
	}
	if err = EnsureOperatingEntityIndexes(context.Background(), ctx); err != nil {
		panic(fmt.Sprintf("[Error]创建经营主体索引:%s", err.Error()))
	}
	if err = EnsureDefaultOperatingEntity(context.Background(), ctx); err != nil {
		panic(fmt.Sprintf("[Error]初始化默认经营主体:%s", err.Error()))
	}
	if err = EnsureOperatingEntityCatalog(ctx); err != nil {
		panic(fmt.Sprintf("[Error]初始化经营主体菜单与接口目录:%s", err.Error()))
	}
	if err = EnsurePartnerAndPlanCatalog(ctx); err != nil {
		panic(fmt.Sprintf("[Error]初始化计划管理与伙伴财务目录:%s", err.Error()))
	}
	if err = EnsureOutboundCatalog(ctx); err != nil {
		panic(fmt.Sprintf("[Error]初始化出库管理与首页权限目录:%s", err.Error()))
	}
	if err = EnsureInboundCatalog(ctx); err != nil {
		panic(fmt.Sprintf("[Error]初始化入库管理权限目录:%s", err.Error()))
	}
	if err = EnsureMaterialQuoteCatalog(ctx); err != nil {
		panic(fmt.Sprintf("[Error]初始化物料报价权限目录:%s", err.Error()))
	}
	if err = EnsureRetiredModulesCleanup(ctx); err != nil {
		panic(fmt.Sprintf("[Error]清理退役模块菜单与接口目录:%s", err.Error()))
	}
	if err = EnsureCoreOperationalIndexes(context.Background(), ctx); err != nil {
		panic(fmt.Sprintf("[Error]创建核心业务性能索引:%s", err.Error()))
	}

	return ctx
}

// func InitMongoDB(c config.Config) *mongo.Database {
func InitMongoDB(c config.Config) *mongo.Client {
	//option
	option := options.Client().ApplyURI(c.MongoDB.URI)
	option.SetAuth(options.Credential{
		AuthMechanism:           "",
		AuthMechanismProperties: nil,
		AuthSource:              "",
		Username:                c.MongoDB.UserName,
		Password:                c.MongoDB.Password,
		PasswordSet:             true,
	})

	// 设置连接超时时间
	option.SetConnectTimeout(10 * time.Second)
	// 设置 Socket 超时时间（需不低于大集合建索引/聚合的 60s 上限，避免误断连）
	option.SetSocketTimeout(60 * time.Second)

	// 设置操作超时时间（默认为 30 秒）
	option.SetMaxConnIdleTime(1 * time.Minute)
	slowThreshold := time.Duration(c.Observability.SlowQueryMs) * time.Millisecond
	option.SetMonitor(NewSlowQueryMonitor(slowThreshold, nil))

	client, err := mongo.Connect(context.Background(), option)
	if err != nil {
		logx.Error("MongoDB 连接失败：", err.Error())
		panic(err)
	}

	err = client.Ping(context.Background(), readpref.Primary())
	if err != nil {
		logx.Error("MongoDB Ping失败：", err.Error())
		panic(err)
	}

	logx.Info("MonogoDB连接成功")

	return client
	//return client.Database(c.MongoDB.Database)
}

func InitCasbin(c config.Config) *casbin.SyncedEnforcer {

	//2.casbin初始化
	//2.1 casbin 数据库连接（使用连接池避免裸单连接断线后永久失效）
	pool := &redigo.Pool{
		MaxIdle:     5,
		MaxActive:   32,
		IdleTimeout: 3 * time.Minute,
		Wait:        true,
		Dial: func() (redigo.Conn, error) {
			opts := []redigo.DialOption{
				redigo.DialConnectTimeout(5 * time.Second),
				redigo.DialReadTimeout(5 * time.Second),
				redigo.DialWriteTimeout(5 * time.Second),
			}
			if c.Casbin.Pass != "" {
				opts = append(opts, redigo.DialPassword(c.Casbin.Pass))
			}
			return redigo.Dial("tcp", c.Casbin.Redis, opts...)
		},
		TestOnBorrow: func(conn redigo.Conn, t time.Time) error {
			if time.Since(t) < time.Minute {
				return nil
			}
			_, err := conn.Do("PING")
			return err
		},
	}
	adapter, err := redisadapter.NewAdapterWithPool(pool)
	if err != nil {
		panic(fmt.Sprintf("casbin数据库连接：%s", err.Error()))
	}
	//2.2 casbin model
	enforcer, err := casbin.NewSyncedEnforcer(c.Casbin.Conf, adapter)
	if err != nil {
		panic("enforcer初始化失败:" + err.Error())
	}

	enforcer.EnableLog(false)

	//2.3 casbin auto load
	enforcer.StartAutoLoadPolicy(time.Minute)

	return enforcer
}

func InitCos(c config.Config) *cos.Client {
	u, err := url.Parse(c.COS.EndPoint)
	if err != nil {
		panic("cos初始化失败:" + err.Error())
	}
	baseUrl := &cos.BaseURL{
		BucketURL: u,
	}

	return cos.NewClient(baseUrl, &http.Client{
		Timeout: 90 * time.Second,
		Transport: &cos.AuthorizationTransport{
			SecretID:  c.COS.SecretID,
			SecretKey: c.COS.SecretKey,
		},
	})
}

func SystemInit(ctx *ServiceContext) {
	id, err := primitive.ObjectIDFromHex(ctx.Config.Ids.SystemInit)
	if err != nil {
		panic(fmt.Sprintf("[Error]解析系统初始化步骤id:%s\n", err.Error()))
	}

	var sysi model.SystemInit
	res := ctx.SystemInitModel.FindOne(context.Background(), bson.M{"_id": id})
	switch res.Err() {
	case nil:
		if e := res.Decode(&sysi); e != nil {
			panic(fmt.Sprintf("[Error]解析系统初始化数据:%s\n", e.Error()))
		}
	case mongo.ErrNoDocuments: //没有数据
		_, e := ctx.SystemInitModel.InsertOne(context.Background(), bson.D{
			{"_id", id},
			{"step", 0},
		})
		if e != nil {
			panic(fmt.Sprintf("[Error]系统初始化步骤写入:%s\n", e.Error()))
		}

		sysi.Id = id
		sysi.Step = 0
	default:
		panic(fmt.Sprintf("[Error]查询系统初始化步骤:%s\n", res.Err().Error()))
	}

	if sysi.Step == 0 {
		//todo:写入api列表[先清空，后写入]
		//todo:写入菜单列表[先清空，后写入]
		//修改系统初始化步骤
		//singleRes := ctx.SystemInitModel.FindOneAndUpdate(context.Background(), bson.M{"_id": id}, bson.M{"step": 1})
		//if singleRes.Err()!=nil{
		//	panic(fmt.Sprintf("[Error]系统初始化步骤gengxin[0->1]:%s", singleRes.Err().Error()))
		//}
	}
}
