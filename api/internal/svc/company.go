package svc

import (
	"api/model"
	"context"
	"strings"

	"go.mongodb.org/mongo-driver/bson"
	"go.mongodb.org/mongo-driver/bson/primitive"
	"go.mongodb.org/mongo-driver/mongo/options"
)

// ResolveCompanyName 查询当前系统的本企业完整名称。
// 优先读取默认启用的 operating_entity 主体全称；若未配置则依次兜底查询 company 集合、
// Config.Ids.Department 对应顶级部门及 type=20 的企业节点，确保各端送货单稳定获取企业全称。
func ResolveCompanyName(ctx context.Context, s *ServiceContext) string {
	if s == nil {
		return ""
	}
	if ctx == nil {
		ctx = context.Background()
	}

	if def, err := ResolveDefaultOperatingEntity(ctx, s); err == nil && strings.TrimSpace(def.Name) != "" {
		return strings.TrimSpace(def.Name)
	}

	proj := options.FindOne().SetProjection(bson.M{"name": 1})

	if s.CompanyModel != nil {
		if idHex := strings.TrimSpace(s.Config.Ids.Company); idHex != "" {
			if id, err := primitive.ObjectIDFromHex(idHex); err == nil {
				var company model.Company
				if err = s.CompanyModel.FindOne(ctx, bson.M{"_id": id}, proj).Decode(&company); err == nil {
					if name := strings.TrimSpace(company.Name); name != "" {
						return name
					}
				}
			}
		}
		var company model.Company
		if err := s.CompanyModel.FindOne(ctx, bson.M{"name": bson.M{"$exists": true, "$ne": ""}}, proj).Decode(&company); err == nil {
			if name := strings.TrimSpace(company.Name); name != "" {
				return name
			}
		}
	}

	return resolveCompanyNameFromDepartment(ctx, s)
}

func resolveCompanyNameFromDepartment(ctx context.Context, s *ServiceContext) string {
	if s == nil || s.DepartmentModel == nil {
		return ""
	}
	proj := options.FindOne().SetProjection(bson.M{"name": 1})
	if deptHex := strings.TrimSpace(s.Config.Ids.Department); deptHex != "" {
		if deptID, err := primitive.ObjectIDFromHex(deptHex); err == nil {
			var dept model.Department
			if err = s.DepartmentModel.FindOne(ctx, bson.M{"_id": deptID}, proj).Decode(&dept); err == nil {
				if name := strings.TrimSpace(dept.Name); name != "" {
					return name
				}
			}
		}
	}
	var dept model.Department
	if err := s.DepartmentModel.FindOne(ctx, bson.M{"type": 20, "name": bson.M{"$exists": true, "$ne": ""}}, proj).Decode(&dept); err == nil {
		if name := strings.TrimSpace(dept.Name); name != "" {
			return name
		}
	}
	return ""
}
