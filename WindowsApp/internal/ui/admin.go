package ui

import (
	"context"
	"fmt"
	"strings"
	"sync/atomic"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
)

var adminMenuPaths = []string{"/acl/user", "/acl/department", "/acl/role", "/acl/menu", "/acl/api"}

type adminUserRow struct {
	Name       string
	Mobile     string
	Email      string
	Department string
	Roles      string
	Status     string
	Remark     string
	Updated    string
}

type adminDepartmentRow struct {
	Name   string
	Code   string
	Parent string
	Sort   string
	Remark string
}

type adminRoleRow struct {
	Name    string
	Status  string
	Parent  string
	Remark  string
	Updated string
}

type adminMenuRow struct {
	Title string
	Kind  string
	Path  string
	Perms string
	Sort  string
}

type adminAPIRow struct {
	Name   string
	Kind   string
	Method string
	URI    string
	Sort   string
}

type adminCatalogOption struct {
	ID    string
	Label string
}

type adminUI struct {
	tab       *walk.TabPage
	innerTabs *walk.TabWidget
	info      *walk.Label
	refresh   *walk.PushButton

	usersPage  *walk.TabPage
	userName   *walk.LineEdit
	userMobile *walk.LineEdit
	userTable  *walk.TableView
	userQuery  *walk.PushButton
	userReset  *walk.PushButton
	userAdd    *walk.PushButton
	userEdit   *walk.PushButton
	userStatus *walk.PushButton
	userRoles  *walk.PushButton
	userPass   *walk.PushButton
	userPrev   *walk.PushButton
	userNext   *walk.PushButton
	userSize   *walk.ComboBox
	users      []api.AdminUser
	userPageNo int
	userTotal  int64
	userCancel context.CancelFunc

	departmentsPage *walk.TabPage
	departmentTable *walk.TableView
	departmentAdd   *walk.PushButton
	departmentEdit  *walk.PushButton
	departments     []api.AdminDepartment
	departmentRows  []adminDepartmentRow

	rolesPage  *walk.TabPage
	roleName   *walk.LineEdit
	roleTable  *walk.TableView
	roleQuery  *walk.PushButton
	roleReset  *walk.PushButton
	roleAdd    *walk.PushButton
	roleEdit   *walk.PushButton
	roleState  *walk.PushButton
	roleMenus  *walk.PushButton
	roleAPIs   *walk.PushButton
	rolePrev   *walk.PushButton
	roleNext   *walk.PushButton
	roleSize   *walk.ComboBox
	roles      []api.AdminRole
	roleList   []api.AdminRole
	rolePageNo int
	roleTotal  int64
	roleCancel context.CancelFunc

	catalogPage *walk.TabPage
	menuTable   *walk.TableView
	apiTable    *walk.TableView
	menus       []api.AdminMenu
	apis        []api.AdminAPI

	generation          int
	userGeneration      int
	roleGeneration      int
	referenceGeneration int
	busy                bool
	initialized         bool
	ctx                 context.Context
	cancel              context.CancelFunc
	closed              atomic.Bool
}

func newAdminUI() *adminUI {
	ctx, cancel := context.WithCancel(context.Background())
	return &adminUI{userPageNo: 1, rolePageNo: 1, ctx: ctx, cancel: cancel}
}

func (state *adminUI) dispose() {
	if state == nil || state.closed.Swap(true) {
		return
	}
	state.generation++
	state.userGeneration++
	state.roleGeneration++
	state.referenceGeneration++
	if state.userCancel != nil {
		state.userCancel()
	}
	if state.roleCancel != nil {
		state.roleCancel()
	}
	state.cancel()
}

func adminMenuAvailable(perms api.Perms) bool {
	return hasAnyMenuPath(perms.Menus, adminMenuPaths...)
}

func (ui *mainUI) adminPageWidget() TabPage {
	if ui.admin == nil {
		ui.admin = newAdminUI()
	}
	state := ui.admin
	pages := make([]TabPage, 0, 4)
	if hasMenuPath(ui.session.Perms.Menus, "/acl/user") {
		pages = append(pages, ui.adminUsersPageWidget(state))
	}
	if hasMenuPath(ui.session.Perms.Menus, "/acl/department") {
		pages = append(pages, ui.adminDepartmentsPageWidget(state))
	}
	if hasMenuPath(ui.session.Perms.Menus, "/acl/role") {
		pages = append(pages, ui.adminRolesPageWidget(state))
	}
	if hasAnyMenuPath(ui.session.Perms.Menus, "/acl/menu", "/acl/api") {
		pages = append(pages, ui.adminCatalogPageWidget(state))
	}
	return TabPage{
		AssignTo: &ui.adminTab,
		Title:    closableTabTitle("系统管理"),
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 8},
		Children: []Widget{
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{Text: "系统管理", Font: Font{Family: "Microsoft YaHei UI", PointSize: 15, Bold: true}},
				Label{Text: "页面入口由账号菜单权限决定，所有读写仍由服务端 API 权限最终校验。", TextColor: secondaryTextColor()},
				HSpacer{},
				PushButton{AssignTo: &state.refresh, Text: "刷新全部", MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.refreshAdminPage, Accessibility: Accessibility{Name: "刷新系统管理全部数据"}},
			}},
			TabWidget{AssignTo: &state.innerTabs, Pages: pages, StretchFactor: 1},
			Label{AssignTo: &state.info, Text: "尚未加载系统管理数据。", TextColor: secondaryTextColor(), Accessibility: Accessibility{Name: "系统管理状态"}},
		},
	}
}

func (ui *mainUI) adminUsersPageWidget(state *adminUI) TabPage {
	return TabPage{
		AssignTo: &state.usersPage,
		Title:    "用户",
		Layout:   VBox{Margins: Margins{Left: 12, Top: 12, Right: 12, Bottom: 10}, Spacing: 8},
		Children: []Widget{
			GroupBox{Title: "筛选条件", Layout: Grid{Columns: 8, Margins: Margins{Left: 12, Top: 8, Right: 12, Bottom: 10}, Spacing: 8}, Children: []Widget{
				Label{Text: "用户名称"},
				LineEdit{AssignTo: &state.userName, CueBanner: "按名称查询", MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "用户名称筛选"}},
				Label{Text: "手机号码"},
				LineEdit{AssignTo: &state.userMobile, CueBanner: "按手机号码查询", MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "用户手机号码筛选"}},
				HSpacer{ColumnSpan: 2},
				PushButton{AssignTo: &state.userReset, Text: "重置", MinSize: Size{Width: 82, Height: 30}, OnClicked: ui.resetAdminUsers},
				PushButton{AssignTo: &state.userQuery, Text: "查询", MinSize: Size{Width: 88, Height: 30}, OnClicked: func() { state.userPageNo = 1; ui.loadAdminUsers() }},
			}},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				PushButton{AssignTo: &state.userAdd, Text: "新增用户", MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.addAdminUser},
				PushButton{AssignTo: &state.userEdit, Text: "编辑用户", Enabled: false, MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.editSelectedAdminUser},
				PushButton{AssignTo: &state.userRoles, Text: "分配角色", Enabled: false, MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.assignSelectedAdminUserRoles},
				PushButton{AssignTo: &state.userStatus, Text: "启用/禁用", Enabled: false, MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.toggleSelectedAdminUserStatus},
				PushButton{AssignTo: &state.userPass, Text: "重置密码", Enabled: false, MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.resetSelectedAdminUserPassword},
				Label{Text: "客户端不提供删除用户。", TextColor: secondaryTextColor()},
				HSpacer{},
			}},
			TableView{
				AssignTo: &state.userTable, AlternatingRowBG: true, ColumnsOrderable: true, StretchFactor: 1,
				Accessibility: Accessibility{Name: "系统用户列表"}, OnCurrentIndexChanged: ui.updateAdminUserActions, OnItemActivated: ui.editSelectedAdminUser,
				Columns: []TableViewColumn{
					{Title: "用户名称", DataMember: "Name", Width: 125}, {Title: "手机号码", DataMember: "Mobile", Width: 130},
					{Title: "Email", DataMember: "Email", Width: 180}, {Title: "部门", DataMember: "Department", Width: 130},
					{Title: "角色", DataMember: "Roles", Width: 180}, {Title: "状态", DataMember: "Status", Width: 75},
					{Title: "备注", DataMember: "Remark", Width: 160}, {Title: "更新时间", DataMember: "Updated", Width: 145},
				},
			},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{Text: "每页"},
				ComboBox{AssignTo: &state.userSize, Model: pageSizeLabels, CurrentIndex: 1, MinSize: Size{Width: 92}, OnCurrentIndexChanged: func() {
					if state.userSize != nil && state.initialized {
						state.userPageNo = 1
						ui.loadAdminUsers()
					}
				}},
				PushButton{AssignTo: &state.userPrev, Text: "上一页", Enabled: false, OnClicked: func() {
					if state.userPageNo > 1 {
						state.userPageNo--
						ui.loadAdminUsers()
					}
				}},
				PushButton{AssignTo: &state.userNext, Text: "下一页", Enabled: false, OnClicked: func() { state.userPageNo++; ui.loadAdminUsers() }},
				HSpacer{},
			}},
		},
	}
}

func (ui *mainUI) adminDepartmentsPageWidget(state *adminUI) TabPage {
	return TabPage{
		AssignTo: &state.departmentsPage,
		Title:    "部门",
		Layout:   VBox{Margins: Margins{Left: 12, Top: 12, Right: 12, Bottom: 10}, Spacing: 8},
		Children: []Widget{
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{Text: "部门层级", Font: Font{Bold: true}},
				Label{Text: "仅新增和编辑，不提供删除。", TextColor: secondaryTextColor()},
				HSpacer{},
				PushButton{AssignTo: &state.departmentAdd, Text: "新增部门", MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.addAdminDepartment},
				PushButton{AssignTo: &state.departmentEdit, Text: "编辑部门", Enabled: false, MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.editSelectedAdminDepartment},
			}},
			TableView{
				AssignTo: &state.departmentTable, AlternatingRowBG: true, ColumnsOrderable: true, StretchFactor: 1,
				Accessibility: Accessibility{Name: "部门层级列表"}, OnCurrentIndexChanged: ui.updateAdminDepartmentActions, OnItemActivated: ui.editSelectedAdminDepartment,
				Columns: []TableViewColumn{
					{Title: "部门名称", DataMember: "Name", Width: 260}, {Title: "部门编码", DataMember: "Code", Width: 160},
					{Title: "上级部门", DataMember: "Parent", Width: 180}, {Title: "排序", DataMember: "Sort", Width: 75},
					{Title: "备注", DataMember: "Remark", Width: 260},
				},
			},
		},
	}
}

func (ui *mainUI) adminRolesPageWidget(state *adminUI) TabPage {
	return TabPage{
		AssignTo: &state.rolesPage,
		Title:    "角色与权限",
		Layout:   VBox{Margins: Margins{Left: 12, Top: 12, Right: 12, Bottom: 10}, Spacing: 8},
		Children: []Widget{
			GroupBox{Title: "筛选条件", Layout: Grid{Columns: 8, Margins: Margins{Left: 12, Top: 8, Right: 12, Bottom: 10}, Spacing: 8}, Children: []Widget{
				Label{Text: "角色名称"},
				LineEdit{AssignTo: &state.roleName, CueBanner: "按角色名称查询", MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "角色名称筛选"}},
				HSpacer{ColumnSpan: 4},
				PushButton{AssignTo: &state.roleReset, Text: "重置", MinSize: Size{Width: 82, Height: 30}, OnClicked: ui.resetAdminRoles},
				PushButton{AssignTo: &state.roleQuery, Text: "查询", MinSize: Size{Width: 88, Height: 30}, OnClicked: func() { state.rolePageNo = 1; ui.loadAdminRoles() }},
			}},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				PushButton{AssignTo: &state.roleAdd, Text: "新增角色", MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.addAdminRole},
				PushButton{AssignTo: &state.roleEdit, Text: "编辑角色", Enabled: false, MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.editSelectedAdminRole},
				PushButton{AssignTo: &state.roleState, Text: "启用/禁用", Enabled: false, MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.toggleSelectedAdminRoleStatus},
				PushButton{AssignTo: &state.roleMenus, Text: "分配菜单", Enabled: false, MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.assignSelectedAdminRoleMenus},
				PushButton{AssignTo: &state.roleAPIs, Text: "分配 API", Enabled: false, MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.assignSelectedAdminRoleAPIs},
				Label{Text: "客户端不提供删除角色。", TextColor: secondaryTextColor()},
				HSpacer{},
			}},
			TableView{
				AssignTo: &state.roleTable, AlternatingRowBG: true, ColumnsOrderable: true, StretchFactor: 1,
				Accessibility: Accessibility{Name: "系统角色列表"}, OnCurrentIndexChanged: ui.updateAdminRoleActions, OnItemActivated: ui.editSelectedAdminRole,
				Columns: []TableViewColumn{
					{Title: "角色名称", DataMember: "Name", Width: 180}, {Title: "状态", DataMember: "Status", Width: 80},
					{Title: "上级角色", DataMember: "Parent", Width: 180}, {Title: "备注", DataMember: "Remark", Width: 280},
					{Title: "更新时间", DataMember: "Updated", Width: 145},
				},
			},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				Label{Text: "每页"},
				ComboBox{AssignTo: &state.roleSize, Model: pageSizeLabels, CurrentIndex: 1, MinSize: Size{Width: 92}, OnCurrentIndexChanged: func() {
					if state.roleSize != nil && state.initialized {
						state.rolePageNo = 1
						ui.loadAdminRoles()
					}
				}},
				PushButton{AssignTo: &state.rolePrev, Text: "上一页", Enabled: false, OnClicked: func() {
					if state.rolePageNo > 1 {
						state.rolePageNo--
						ui.loadAdminRoles()
					}
				}},
				PushButton{AssignTo: &state.roleNext, Text: "下一页", Enabled: false, OnClicked: func() { state.rolePageNo++; ui.loadAdminRoles() }},
				HSpacer{},
			}},
		},
	}
}

func (ui *mainUI) adminCatalogPageWidget(state *adminUI) TabPage {
	catalogs := make([]Widget, 0, 2)
	if hasMenuPath(ui.session.Perms.Menus, "/acl/menu") {
		catalogs = append(catalogs, GroupBox{Title: "菜单目录", StretchFactor: 1, Layout: VBox{Margins: Margins{Left: 8, Top: 8, Right: 8, Bottom: 8}}, Children: []Widget{
			TableView{AssignTo: &state.menuTable, AlternatingRowBG: true, ColumnsOrderable: true, StretchFactor: 1, Accessibility: Accessibility{Name: "只读菜单目录"}, Columns: []TableViewColumn{
				{Title: "名称", DataMember: "Title", Width: 240}, {Title: "类型", DataMember: "Kind", Width: 75}, {Title: "路径", DataMember: "Path", Width: 220}, {Title: "权限标识", DataMember: "Perms", Width: 240}, {Title: "排序", DataMember: "Sort", Width: 70},
			}},
		}})
	}
	if hasMenuPath(ui.session.Perms.Menus, "/acl/api") {
		catalogs = append(catalogs, GroupBox{Title: "API 目录", StretchFactor: 1, Layout: VBox{Margins: Margins{Left: 8, Top: 8, Right: 8, Bottom: 8}}, Children: []Widget{
			TableView{AssignTo: &state.apiTable, AlternatingRowBG: true, ColumnsOrderable: true, StretchFactor: 1, Accessibility: Accessibility{Name: "只读 API 目录"}, Columns: []TableViewColumn{
				{Title: "名称", DataMember: "Name", Width: 240}, {Title: "类型", DataMember: "Kind", Width: 75}, {Title: "方法", DataMember: "Method", Width: 80}, {Title: "URI", DataMember: "URI", Width: 340}, {Title: "排序", DataMember: "Sort", Width: 70},
			}},
		}})
	}
	return TabPage{
		AssignTo: &state.catalogPage,
		Title:    "权限目录（只读）",
		Layout:   VBox{Margins: Margins{Left: 12, Top: 12, Right: 12, Bottom: 10}, Spacing: 8},
		Children: []Widget{
			Label{Text: "Windows 客户端只读取菜单与 API 目录，用于角色授权；不提供目录增删改。", TextColor: secondaryTextColor()},
			VSplitter{HandleWidth: 4, StretchFactor: 1, Children: catalogs},
		},
	}
}

func (ui *mainUI) initializeAdminPage() {
	state := ui.admin
	if state == nil || ui.adminTab == nil || state.initialized {
		return
	}
	state.initialized = true
	state.generation++
	if state.userName != nil {
		state.userName.KeyDown().Attach(func(key walk.Key) {
			if key == walk.KeyReturn {
				state.userPageNo = 1
				ui.loadAdminUsers()
			}
		})
		state.userMobile.KeyDown().Attach(func(key walk.Key) {
			if key == walk.KeyReturn {
				state.userPageNo = 1
				ui.loadAdminUsers()
			}
		})
	}
	if state.roleName != nil {
		state.roleName.KeyDown().Attach(func(key walk.Key) {
			if key == walk.KeyReturn {
				state.rolePageNo = 1
				ui.loadAdminRoles()
			}
		})
	}
	ui.refreshAdminPage()
}

func (ui *mainUI) releaseAdminPage() {
	if ui.admin != nil {
		ui.admin.dispose()
	}
	ui.admin = nil
	ui.adminTab = nil
}

func (ui *mainUI) refreshAdminPage() {
	state := ui.admin
	if state == nil || state.closed.Load() || state.busy {
		return
	}
	ui.loadAdminReferences()
	if state.usersPage != nil {
		ui.loadAdminUsers()
	}
	if state.rolesPage != nil {
		ui.loadAdminRoles()
	}
}

func (ui *mainUI) loadAdminReferences() {
	state := ui.admin
	if state == nil || state.closed.Load() {
		return
	}
	state.referenceGeneration++
	generation := state.referenceGeneration
	state.info.SetText("正在加载部门、角色和权限目录……")
	guardedGo(func() {
		var departments []api.AdminDepartment
		var roleList []api.AdminRole
		var menus []api.AdminMenu
		var apis []api.AdminAPI
		var failures []string
		if state.usersPage != nil || state.departmentsPage != nil {
			var err error
			departments, err = ui.session.Client.AdminDepartments(state.ctx)
			if err != nil {
				failures = append(failures, "部门："+requestFailureText(err))
			}
		}
		if state.usersPage != nil || state.rolesPage != nil {
			var err error
			roleList, err = ui.session.Client.AdminRoleList(state.ctx, "")
			if err != nil {
				failures = append(failures, "角色："+requestFailureText(err))
			}
		}
		if state.rolesPage != nil || hasMenuPath(ui.session.Perms.Menus, "/acl/menu") {
			var err error
			menus, err = ui.session.Client.AdminMenus(state.ctx)
			if err != nil {
				failures = append(failures, "菜单："+requestFailureText(err))
			}
		}
		if state.rolesPage != nil || hasMenuPath(ui.session.Perms.Menus, "/acl/api") {
			var err error
			apis, err = ui.session.Client.AdminAPIs(state.ctx)
			if err != nil {
				failures = append(failures, "API："+requestFailureText(err))
			}
		}
		if state.ctx.Err() != nil || state.closed.Load() {
			return
		}
		safeSyncIfOpen(ui.window, &state.closed, func() {
			if state != ui.admin || generation != state.referenceGeneration {
				return
			}
			state.departments = departments
			state.roleList = roleList
			state.menus = menus
			state.apis = apis
			state.departmentRows = flattenAdminDepartmentRows(departments, "", "")
			if state.departmentTable != nil {
				_ = state.departmentTable.SetModel(state.departmentRows)
			}
			if state.menuTable != nil {
				_ = state.menuTable.SetModel(flattenAdminMenuRows(menus, ""))
			}
			if state.apiTable != nil {
				_ = state.apiTable.SetModel(flattenAdminAPIRows(apis, ""))
			}
			ui.updateAdminDepartmentActions()
			ui.updateAdminUserActions()
			ui.updateAdminRoleActions()
			if len(failures) > 0 {
				state.info.SetText("部分系统管理数据加载失败：" + strings.Join(failures, "；"))
			} else {
				state.info.SetText(fmt.Sprintf("系统管理数据已刷新：%d 个部门、%d 个角色、%d 个菜单项、%d 个 API 项。", len(state.departmentRows), len(roleList), len(flattenAdminMenuRows(menus, "")), len(flattenAdminAPIRows(apis, ""))))
			}
		})
	})
}

func (ui *mainUI) loadAdminUsers() {
	state := ui.admin
	if state == nil || state.userTable == nil || state.busy {
		return
	}
	if state.userCancel != nil {
		state.userCancel()
	}
	ctx, cancel := context.WithCancel(state.ctx)
	state.userCancel = cancel
	page := state.userPageNo
	size := selectedPageSize(state.userSize)
	name := state.userName.Text()
	mobile := state.userMobile.Text()
	state.userGeneration++
	generation := state.userGeneration
	state.userQuery.SetEnabled(false)
	state.userReset.SetEnabled(false)
	state.info.SetText("正在加载系统用户……")
	guardedGo(func() {
		result, err := ui.session.Client.AdminUsers(ctx, page, size, name, mobile)
		if ctx.Err() != nil || state.closed.Load() {
			return
		}
		safeSyncIfOpen(ui.window, &state.closed, func() {
			if state != ui.admin || generation != state.userGeneration || state.userTable == nil {
				return
			}
			state.userQuery.SetEnabled(true)
			state.userReset.SetEnabled(true)
			if err != nil {
				state.info.SetText("用户加载失败：" + requestFailureText(err))
				return
			}
			state.users = result.List
			state.userTotal = result.Total
			rows := make([]adminUserRow, 0, len(result.List))
			for _, user := range result.List {
				rows = append(rows, adminUserRow{Name: user.Name, Mobile: user.Mobile, Email: user.Email, Department: user.DepartmentName, Roles: strings.Join(user.RoleNames, "、"), Status: user.Status, Remark: user.Remark, Updated: formatAdminTime(user.UpdatedAt)})
			}
			_ = state.userTable.SetModel(rows)
			state.userPrev.SetEnabled(page > 1)
			state.userNext.SetEnabled(int64(page*size) < result.Total)
			ui.updateAdminUserActions()
			state.info.SetText(fmt.Sprintf("用户：第 %d 页，本页 %d 条，共 %d 条。", page, len(rows), result.Total))
		})
	})
}

func (ui *mainUI) loadAdminRoles() {
	state := ui.admin
	if state == nil || state.roleTable == nil || state.busy {
		return
	}
	if state.roleCancel != nil {
		state.roleCancel()
	}
	ctx, cancel := context.WithCancel(state.ctx)
	state.roleCancel = cancel
	page := state.rolePageNo
	size := selectedPageSize(state.roleSize)
	name := state.roleName.Text()
	state.roleGeneration++
	generation := state.roleGeneration
	state.roleQuery.SetEnabled(false)
	state.roleReset.SetEnabled(false)
	state.info.SetText("正在加载系统角色……")
	guardedGo(func() {
		result, err := ui.session.Client.AdminRoles(ctx, page, size, name)
		if ctx.Err() != nil || state.closed.Load() {
			return
		}
		safeSyncIfOpen(ui.window, &state.closed, func() {
			if state != ui.admin || generation != state.roleGeneration || state.roleTable == nil {
				return
			}
			state.roleQuery.SetEnabled(true)
			state.roleReset.SetEnabled(true)
			if err != nil {
				state.info.SetText("角色加载失败：" + requestFailureText(err))
				return
			}
			state.roles = result.List
			state.roleTotal = result.Total
			parentNames := make(map[string]string, len(state.roleList))
			for _, role := range state.roleList {
				parentNames[role.ID] = role.Name
			}
			rows := make([]adminRoleRow, 0, len(result.List))
			for _, role := range result.List {
				rows = append(rows, adminRoleRow{Name: role.Name, Status: role.Status, Parent: parentNames[role.ParentID], Remark: role.Remark, Updated: formatAdminTime(role.UpdatedAt)})
			}
			_ = state.roleTable.SetModel(rows)
			state.rolePrev.SetEnabled(page > 1)
			state.roleNext.SetEnabled(int64(page*size) < result.Total)
			ui.updateAdminRoleActions()
			state.info.SetText(fmt.Sprintf("角色：第 %d 页，本页 %d 条，共 %d 条。", page, len(rows), result.Total))
		})
	})
}
