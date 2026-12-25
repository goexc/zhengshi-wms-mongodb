package svc

import (
	"api/model"
	"errors"
	"testing"

	"go.mongodb.org/mongo-driver/mongo"
)

func TestRetiredModulesCleanupPredicates(t *testing.T) {
	for _, path := range []string{
		"/warehouse",
		"/warehouse/warehouse",
		"/warehouse/zone",
		"/warehouse/rack",
		"/warehouse/bin",
		"/warehouse_zone",
		"/inventory",
		"/inventory/record",
		"/product",
		"/product/spu",
		"/product/sku",
		"/supplier",
		"/supplier/index",
		"/screen",
		"/material/category",
		"/material/category/index",
		"/account",
		"/account/center",
		"/account/profile",
		"/account_center",
		"/account-center",
		"/acl/account",
		"/profile",
		"/personal",
		"/user_center",
		"/user-center",
	} {
		if !isRetiredModuleMenuPath(path) {
			t.Fatalf("expected retired menu path %q to match", path)
		}
	}

	for _, activePath := range []string{
		"/home",
		"/business_partner",
		"/business_partner/supplier",
		"/business_partner/customer",
		"/business_partner/carrier",
		"/finance",
		"/finance/acceptance",
		"/finance/invoice",
		"/finance/supplier-invoice",
		"/finance/invoice-reconciliation",
		"/material",
		"/material/list",
		"/material/quote",
		"/inbound",
		"/inbound/receipt",
		"/inbound/report",
		"/outbound",
		"/outbound/receipt",
		"/outbound/report",
		"/plan",
		"/acl/user",
		"/acl/role",
		"/acl/menu",
		"/acl/app_version",
		"/image",
	} {
		if isRetiredModuleMenuPath(activePath) {
			t.Fatalf("active menu path %q must NOT match retired rule", activePath)
		}
	}

	for _, comp := range []string{
		"/warehouse/warehouse/index",
		"warehouse/bin/index.vue",
		"/inventory/record",
		"/product/spu/index",
		"/supplier/index",
		"/src/views/supplier/index.vue",
		"/screen/index",
		"/material/category/index",
		"/src/views/material/category/index.vue",
		"/account/index",
		"/account/center/index",
		"/src/views/account/profile/index.vue",
		"/acl/account/index",
		"/profile/index",
		"/user_center/index",
	} {
		if !isRetiredModuleComponent(comp) {
			t.Fatalf("expected retired component %q to match", comp)
		}
	}

	for _, activeComp := range []string{
		"/business_partner/supplier/index",
		"/src/views/business_partner/supplier/index.vue",
		"/finance/supplier-invoice/index",
		"/inbound/receipt/index",
		"/outbound/receipt/index",
		"/material/list/index",
		"/material/quote/index",
		"/acl/user/index",
	} {
		if isRetiredModuleComponent(activeComp) {
			t.Fatalf("active component %q must NOT match retired rule", activeComp)
		}
	}

	for _, perm := range []string{
		"warehouse:warehouse:status",
		"warehouse:zone:edit",
		"warehouse:rack:delete",
		"warehouse:bin:list",
		"inventory:list",
		"product:spu:list",
		"material:category",
		"material:category:list",
		"material:category:add",
		"material:category:edit",
		"material:category:delete",
		"account",
		"account:profile",
		"account:edit",
		"account:password",
		"account:avatar",
		"account_center:view",
		"profile:edit",
	} {
		if !isRetiredModuleButtonPerm(perm) {
			t.Fatalf("expected retired button perm %q to match", perm)
		}
	}

	for _, accountMenu := range []model.Menu{
		{Path: "/account", Title: "账户中心"},
		{Path: "/custom", Title: "账户中心"},
		{Path: "/custom", Title: "账号中心"},
		{Path: "/custom", Name: "AccountCenter"},
		{Path: "/custom", Name: "account_center"},
		{Path: "/custom", Perms: "account"},
		{Path: "/custom", Perms: "account:center"},
	} {
		if !isRetiredAccountCenterMenu(accountMenu) {
			t.Fatalf("expected retired account center menu %+v to match", accountMenu)
		}
	}
	for _, activeMenu := range []model.Menu{
		{Path: "/acl/user", Name: "User", Title: "用户管理", Component: "/acl/user/index", Perms: "acl:user"},
		{Path: "/home", Name: "Home", Title: "首页", Component: "/home/index", Perms: "home"},
	} {
		if isRetiredAccountCenterMenu(activeMenu) {
			t.Fatalf("active menu %+v must NOT match retired account center rule", activeMenu)
		}
	}

	for _, api := range []struct{ method, uri string }{
		{"GET", "/warehouse"},
		{"GET", "/warehouse/tree"},
		{"PATCH", "/warehouse/status"},
		{"GET", "/warehouse_zone/list"},
		{"POST", "/warehouse_rack"},
		{"PUT", "/warehouse_bin"},
		{"GET", "/inventory"},
		{"GET", "/inventory/list"},
		{"GET", "/inventory/record"},
		{"GET", "/supplier/orders"},
		{"DELETE", "/supplier/orders"},
		{"GET", "/customer/recount"},
		{"GET", "/material/category"},
		{"POST", "/material/category"},
		{"PUT", "/material/category"},
		{"DELETE", "/material/category"},
	} {
		if !isRetiredModuleAPI(api.method, api.uri) {
			t.Fatalf("expected retired API %s %s to match", api.method, api.uri)
		}
	}

	// 交叉断言：所有现行目录的按钮与 API 都绝不能命中任何退役清理规则
	allActiveButtons := make([]model.Menu, 0)
	allActiveButtons = append(allActiveButtons, outboundButtonEntries()...)
	allActiveButtons = append(allActiveButtons, inboundButtonEntries()...)
	allActiveButtons = append(allActiveButtons, planButtonEntries()...)
	allActiveButtons = append(allActiveButtons, appVersionButtonEntries()...)
	for _, btn := range allActiveButtons {
		if isRetiredModuleButtonPerm(btn.Perms) {
			t.Fatalf("active button %s matched retired button cleanup", btn.Perms)
		}
	}
	if isRetiredModuleButtonPerm("business_partner:supplier:transaction") {
		t.Fatal("business_partner:supplier:transaction must not match retired button cleanup")
	}
	for _, activePerm := range []string{
		"material",
		"material:list",
		"material:quote",
		"material:material:edit",
		"material:material:delete",
	} {
		if isRetiredModuleButtonPerm(activePerm) {
			t.Fatalf("active material perm %s must NOT match retired button cleanup", activePerm)
		}
	}

	allActiveAPIs := make([]model.Api, 0)
	allActiveAPIs = append(allActiveAPIs, financeAPIEntries()...)
	allActiveAPIs = append(allActiveAPIs, outboundAPIEntries()...)
	allActiveAPIs = append(allActiveAPIs, inboundAPIEntries()...)
	allActiveAPIs = append(allActiveAPIs, partnerPlanAPIEntries()...)
	allActiveAPIs = append(allActiveAPIs, materialQuoteAPIEntries()...)
	allActiveAPIs = append(allActiveAPIs, appVersionAPIEntries()...)
	for _, api := range allActiveAPIs {
		if isRetiredModuleAPI(api.Method, api.Uri) {
			t.Fatalf("active API %s %s matched retired API cleanup", api.Method, api.Uri)
		}
	}

	// 现行自助账号与物料主接口被四端共用，必须保留不被误删
	for _, activeAPI := range []struct{ method, uri string }{
		{"GET", "/account/profile"},
		{"GET", "/account/menu"},
		{"PATCH", "/account/password"},
		{"POST", "/account/password"},
		{"PATCH", "/account/avatar"},
		{"GET", "/material"},
		{"POST", "/material"},
		{"PUT", "/material"},
		{"DELETE", "/material"},
		{"GET", "/material/info"},
		{"GET", "/material/price"},
		{"POST", "/material/price/latest"},
		{"DELETE", "/material/price"},
	} {
		if isRetiredModuleAPI(activeAPI.method, activeAPI.uri) {
			t.Fatalf("active API %s %s must NOT match retired API cleanup", activeAPI.method, activeAPI.uri)
		}
	}

	if !isIgnorableDropIndexError(nil) {
		t.Fatal("nil error must be ignorable")
	}
	if !isIgnorableDropIndexError(mongo.CommandError{Code: 27, Message: "index not found with name [idx_material_category_id]"}) {
		t.Fatal("IndexNotFound (code 27) must be ignorable")
	}
	if !isIgnorableDropIndexError(mongo.CommandError{Code: 26, Message: "ns not found"}) {
		t.Fatal("NamespaceNotFound (code 26) must be ignorable")
	}
	if isIgnorableDropIndexError(errors.New("connection reset by peer")) {
		t.Fatal("unrelated error must not be ignored")
	}
}
