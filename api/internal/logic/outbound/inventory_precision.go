package outbound

import (
	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo"
)

const (
	// inventoryQtyEpsilon 吸收 IEEE-754 二进制浮点表示误差（例如 0.3 - 0.1 = 0.19999999999999998），
	// 避免合法扣减/释放因极小二进制尾差误判 409 或留下 1e-17 级幽灵锁定。
	inventoryQtyEpsilon = 1e-9
	// inventoryQtyPrecision 库存数量落库统一四舍五入至 6 位小数（同时完全兼容既有 BSON double 文档）。
	inventoryQtyPrecision = 6
)

func inventoryAllocatableExpr() bson.M {
	return bson.M{
		"$add": bson.A{
			bson.M{"$subtract": bson.A{
				bson.M{"$ifNull": bson.A{"$available_quantity", 0}},
				bson.M{"$add": bson.A{
					bson.M{"$ifNull": bson.A{"$locked_quantity", 0}},
					bson.M{"$ifNull": bson.A{"$frozen_quantity", 0}},
				}},
			}},
			inventoryQtyEpsilon,
		},
	}
}

// inventoryAllocatableFilter 校验可分配余量（available - locked - frozen + eps >= qty）。
func inventoryAllocatableFilter(inventoryID primitive.ObjectID, materialID string, qty float64) bson.M {
	return bson.M{
		"_id":         inventoryID,
		"material_id": materialID,
		"$expr": bson.M{
			"$gte": bson.A{inventoryAllocatableExpr(), qty},
		},
	}
}

// inventoryLockUpdate 将 locked_quantity 增加 qty 并按 6 位小数规整，消除累加浮点尾差。
func inventoryLockUpdate(qty float64) mongo.Pipeline {
	return mongo.Pipeline{
		bson.D{{Key: "$set", Value: bson.D{
			{Key: "locked_quantity", Value: bson.D{{Key: "$round", Value: bson.A{
				bson.D{{Key: "$add", Value: bson.A{
					bson.D{{Key: "$ifNull", Value: bson.A{"$locked_quantity", 0}}},
					qty,
				}}},
				inventoryQtyPrecision,
			}}}},
		}}},
	}
}

// inventoryPickFilter 校验拣货时 locked_quantity 与 available_quantity 均满足扣减量（含容差）。
func inventoryPickFilter(inventoryID primitive.ObjectID, materialID string, qty float64) bson.M {
	threshold := qty - inventoryQtyEpsilon
	if threshold < 0 {
		threshold = 0
	}
	return bson.M{
		"_id":                inventoryID,
		"material_id":        materialID,
		"locked_quantity":    bson.M{"$gte": threshold},
		"available_quantity": bson.M{"$gte": threshold},
	}
}

// inventoryPickUpdate 同步扣减 locked_quantity 与 available_quantity，规整到 6 位小数且钳制非负（防幽灵锁定）。
func inventoryPickUpdate(qty float64) mongo.Pipeline {
	return mongo.Pipeline{
		bson.D{{Key: "$set", Value: bson.D{
			{Key: "locked_quantity", Value: roundedNonNegativeSubtract("$locked_quantity", qty)},
			{Key: "available_quantity", Value: roundedNonNegativeSubtract("$available_quantity", qty)},
		}}},
	}
}

// inventoryFastDeductUpdate 极速出库直接扣减 available_quantity 并规整钳制非负。
func inventoryFastDeductUpdate(qty float64) mongo.Pipeline {
	return mongo.Pipeline{
		bson.D{{Key: "$set", Value: bson.D{
			{Key: "available_quantity", Value: roundedNonNegativeSubtract("$available_quantity", qty)},
		}}},
	}
}

// inventoryRemoveUpdate 删单回滚时按 6 位小数释放锁定与/或恢复可用库存，并钳制 locked_quantity 非负。
func inventoryRemoveUpdate(release, restore float64) mongo.Pipeline {
	setFields := bson.D{}
	if release > 0 {
		setFields = append(setFields, bson.E{
			Key:   "locked_quantity",
			Value: roundedNonNegativeSubtract("$locked_quantity", release),
		})
	}
	if restore > 0 {
		setFields = append(setFields, bson.E{
			Key: "available_quantity",
			Value: bson.D{{Key: "$round", Value: bson.A{
				bson.D{{Key: "$add", Value: bson.A{
					bson.D{{Key: "$ifNull", Value: bson.A{"$available_quantity", 0}}},
					restore,
				}}},
				inventoryQtyPrecision,
			}}},
		})
	}
	return mongo.Pipeline{bson.D{{Key: "$set", Value: setFields}}}
}

func inventoryReleaseMinThreshold(release float64) float64 {
	threshold := release - inventoryQtyEpsilon
	if threshold < 0 {
		return 0
	}
	return threshold
}

func roundedNonNegativeSubtract(field string, qty float64) bson.D {
	return bson.D{{Key: "$max", Value: bson.A{
		float64(0),
		bson.D{{Key: "$round", Value: bson.A{
			bson.D{{Key: "$subtract", Value: bson.A{
				bson.D{{Key: "$ifNull", Value: bson.A{field, 0}}},
				qty,
			}}},
			inventoryQtyPrecision,
		}}},
	}}}
}
