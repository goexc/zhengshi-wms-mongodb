package ui

import (
	"context"
	"fmt"
	"strings"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
)

type adminUserFormResult struct {
	Create api.AdminUserCreateRequest
	Update api.AdminUserUpdateRequest
}

func (ui *mainUI) addAdminUser() {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	result, ok := editAdminUserDialog(ui.window, state, nil)
	if !ok {
		return
	}
	ui.runAdminWrite("新增用户", func(ctx context.Context) error { return ui.session.Client.CreateAdminUser(ctx, result.Create) }, func() {
		state.userPageNo = 1
		ui.loadAdminUsers()
		ui.loadAdminReferences()
	})
}

func (ui *mainUI) editSelectedAdminUser() {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	user, ok := ui.selectedAdminUser()
	if !ok {
		return
	}
	result, ok := editAdminUserDialog(ui.window, state, &user)
	if !ok {
		return
	}
	ui.runAdminWrite("编辑用户", func(ctx context.Context) error { return ui.session.Client.UpdateAdminUser(ctx, result.Update) }, func() {
		ui.loadAdminUsers()
		ui.loadAdminReferences()
	})
}

func editAdminUserDialog(owner walk.Form, state *adminUI, existing *api.AdminUser) (adminUserFormResult, bool) {
	var result adminUserFormResult
	if len(state.departments) == 0 || len(state.roleList) == 0 {
		walk.MsgBox(owner, "基础数据未就绪", "部门或角色列表尚未加载成功，请先刷新系统管理数据。", walk.MsgBoxIconWarning)
		return result, false
	}
	var dlg *walk.Dialog
	var nameEdit, passwordEdit, mobileEdit, emailEdit, remarkEdit *walk.LineEdit
	var sexCombo, departmentCombo, statusCombo *walk.ComboBox
	var roleList *walk.ListBox
	var info *walk.Label
	var save *walk.PushButton
	departments := flattenAdminDepartmentOptions(state.departments, "", map[string]bool{})
	departmentLabels := optionLabels("请选择部门", departments)
	var existingRoleIDs []string
	if existing != nil {
		existingRoleIDs = existing.RoleIDs
	}
	assignableRoles := assignableAdminRoles(state.roleList, existingRoleIDs)
	roleLabels := make([]string, len(assignableRoles))
	for index, role := range assignableRoles {
		roleLabels[index] = role.Name
		if role.Status != "启用" {
			roleLabels[index] += "（" + role.Status + "）"
		}
	}
	isCreate := existing == nil
	title := "新增用户"
	if !isCreate {
		title = "编辑用户 - " + existing.Name
	}
	children := []Widget{
		Label{Text: "账号名称 *"}, LineEdit{AssignTo: &nameEdit, CueBanner: "2-21 个字符", Accessibility: Accessibility{Name: "系统用户账号名称"}},
	}
	if isCreate {
		children = append(children, Label{Text: "初始密码 *"}, LineEdit{AssignTo: &passwordEdit, PasswordMode: true, CueBanner: "至少 6 位", Accessibility: Accessibility{Name: "系统用户初始密码"}})
	}
	children = append(children,
		Label{Text: "手机号码 *"}, LineEdit{AssignTo: &mobileEdit, CueBanner: "11 位手机号", Accessibility: Accessibility{Name: "系统用户手机号码"}},
		Label{Text: "Email"}, LineEdit{AssignTo: &emailEdit, CueBanner: "可选", Accessibility: Accessibility{Name: "系统用户 Email"}},
		Label{Text: "性别 *"}, ComboBox{AssignTo: &sexCombo, Model: []string{"男", "女"}, CurrentIndex: 0, Accessibility: Accessibility{Name: "系统用户性别"}},
		Label{Text: "部门 *"}, ComboBox{AssignTo: &departmentCombo, Model: departmentLabels, CurrentIndex: 0, Accessibility: Accessibility{Name: "系统用户部门"}},
		Label{Text: "状态 *"}, ComboBox{AssignTo: &statusCombo, Model: []string{"启用", "禁用"}, CurrentIndex: 0, Enabled: !isCreate, Accessibility: Accessibility{Name: "系统用户状态"}},
		Label{Text: "角色 *"}, ListBox{AssignTo: &roleList, Model: roleLabels, MultiSelection: true, MinSize: Size{Height: 120}, Accessibility: Accessibility{Name: "系统用户角色多选列表"}},
		Label{Text: "备注"}, LineEdit{AssignTo: &remarkEdit, CueBanner: "可选", Accessibility: Accessibility{Name: "系统用户备注"}},
	)
	err := Dialog{
		AssignTo: &dlg, Title: title, MinSize: Size{Width: 600, Height: 520}, Size: Size{Width: 700, Height: 640},
		Layout: VBox{Margins: Margins{Left: 16, Top: 16, Right: 16, Bottom: 14}, Spacing: 10},
		Children: []Widget{
			GroupBox{Title: "用户资料", Layout: Grid{Columns: 2, Margins: Margins{Left: 14, Top: 10, Right: 14, Bottom: 12}, Spacing: 8}, Children: children},
			Label{AssignTo: &info, Text: "带 * 的项目为必填；角色至少选择一个。", TextColor: secondaryTextColor()},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{HSpacer{}, PushButton{Text: "取消", MinSize: Size{Width: 80, Height: 30}, OnClicked: func() { dlg.Cancel() }}, PushButton{AssignTo: &save, Text: "保存", MinSize: Size{Width: 88, Height: 30}}}},
		},
	}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "无法打开用户编辑", err.Error(), walk.MsgBoxIconError)
		return result, false
	}
	if existing != nil {
		nameEdit.SetText(existing.Name)
		mobileEdit.SetText(existing.Mobile)
		emailEdit.SetText(existing.Email)
		remarkEdit.SetText(existing.Remark)
		if existing.Sex == "女" {
			sexCombo.SetCurrentIndex(1)
		}
		statusCombo.SetCurrentIndex(0)
		if existing.Status == "禁用" {
			statusCombo.SetCurrentIndex(1)
		}
		departmentCombo.SetCurrentIndex(optionIndexByID(departments, existing.DepartmentID))
		roleList.SetSelectedIndexes(roleIndexesByIDs(existing.RoleIDs, assignableRoles))
	}
	accepted := false
	apply := func() {
		name := strings.TrimSpace(nameEdit.Text())
		if len([]rune(name)) < 2 || len([]rune(name)) > 21 {
			info.SetText("账号名称必须为 2-21 个字符。")
			nameEdit.SetFocus()
			return
		}
		password := ""
		if isCreate {
			password = strings.TrimSpace(passwordEdit.Text())
			if len([]rune(password)) < 6 {
				info.SetText("初始密码至少需要 6 位。")
				passwordEdit.SetFocus()
				return
			}
		}
		mobile := strings.TrimSpace(mobileEdit.Text())
		if !isSimpleMobile(mobile) {
			info.SetText("手机号码必须是 11 位数字。")
			mobileEdit.SetFocus()
			return
		}
		email := strings.TrimSpace(emailEdit.Text())
		if email != "" && (!strings.Contains(email, "@") || strings.HasPrefix(email, "@") || strings.HasSuffix(email, "@")) {
			info.SetText("Email 格式不正确。")
			emailEdit.SetFocus()
			return
		}
		departmentID := selectedOptionID(departmentCombo, departments)
		if departmentID == "" {
			info.SetText("请选择部门。")
			departmentCombo.SetFocus()
			return
		}
		roleIDs := selectedAdminOptionIDs(roleList, assignableRoles)
		if len(roleIDs) == 0 {
			info.SetText("至少需要选择一个角色。")
			roleList.SetFocus()
			return
		}
		sex := sexCombo.Text()
		status := statusCombo.Text()
		remark := strings.TrimSpace(remarkEdit.Text())
		if isCreate {
			result.Create = api.AdminUserCreateRequest{Name: name, Password: password, Sex: sex, DepartmentID: departmentID, RoleIDs: roleIDs, Mobile: mobile, Email: email, Status: "启用", Remark: remark}
		} else {
			result.Update = api.AdminUserUpdateRequest{ID: existing.ID, Name: name, Sex: sex, DepartmentID: departmentID, RoleIDs: roleIDs, Mobile: mobile, Email: email, Status: status, Remark: remark}
		}
		accepted = true
		dlg.Accept()
	}
	save.Clicked().Attach(apply)
	dlg.Run()
	return result, accepted
}

func roleIndexesByIDs(ids []string, roles []api.AdminRole) []int {
	wanted := make(map[string]bool, len(ids))
	for _, id := range ids {
		wanted[strings.TrimSpace(id)] = true
	}
	var result []int
	for index, role := range roles {
		if wanted[role.ID] {
			result = append(result, index)
		}
	}
	return result
}

func assignableAdminRoles(roles []api.AdminRole, existingIDs []string) []api.AdminRole {
	existing := make(map[string]bool, len(existingIDs))
	for _, id := range existingIDs {
		existing[strings.TrimSpace(id)] = true
	}
	result := make([]api.AdminRole, 0, len(roles))
	for _, role := range roles {
		if role.Status == "启用" || existing[role.ID] {
			result = append(result, role)
		}
	}
	return result
}

func isSimpleMobile(value string) bool {
	if len(value) != 11 {
		return false
	}
	for _, character := range value {
		if character < '0' || character > '9' {
			return false
		}
	}
	return true
}

func (ui *mainUI) assignSelectedAdminUserRoles() {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	user, ok := ui.selectedAdminUser()
	if !ok {
		return
	}
	if len(state.roleList) == 0 {
		walk.MsgBox(ui.window, "角色未加载", "请先刷新系统管理数据。", walk.MsgBoxIconWarning)
		return
	}
	assignableRoles := assignableAdminRoles(state.roleList, user.RoleIDs)
	var dlg *walk.Dialog
	var list *walk.ListBox
	var info *walk.Label
	var apply *walk.PushButton
	labels := make([]string, len(assignableRoles))
	for index, role := range assignableRoles {
		labels[index] = role.Name + "（" + role.Status + "）"
	}
	accepted := false
	err := Dialog{AssignTo: &dlg, Title: "分配角色 - " + user.Name, MinSize: Size{Width: 520, Height: 480}, Size: Size{Width: 600, Height: 560}, Layout: VBox{Margins: Margins{Left: 16, Top: 16, Right: 16, Bottom: 14}, Spacing: 10}, Children: []Widget{
		Label{Text: "用户：" + user.Name + "（" + user.Mobile + "）", Font: Font{Bold: true}},
		Label{Text: "选择一个或多个角色；保存后会重新读取用户列表。", TextColor: secondaryTextColor()},
		ListBox{AssignTo: &list, Model: labels, MultiSelection: true, StretchFactor: 1, Accessibility: Accessibility{Name: "为用户分配角色"}},
		Label{AssignTo: &info, Text: "至少选择一个角色。", TextColor: secondaryTextColor()},
		Composite{Layout: HBox{Spacing: 8}, Children: []Widget{HSpacer{}, PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }}, PushButton{AssignTo: &apply, Text: "保存分配"}}},
	}}.Create(ui.window)
	if err != nil {
		walk.MsgBox(ui.window, "无法分配角色", err.Error(), walk.MsgBoxIconError)
		return
	}
	list.SetSelectedIndexes(roleIndexesByIDs(user.RoleIDs, assignableRoles))
	var roleIDs []string
	apply.Clicked().Attach(func() {
		roleIDs = selectedAdminOptionIDs(list, assignableRoles)
		if len(roleIDs) == 0 {
			info.SetText("至少需要选择一个角色。")
			list.SetFocus()
			return
		}
		accepted = true
		dlg.Accept()
	})
	dlg.Run()
	if !accepted {
		return
	}
	if walk.MsgBox(ui.window, "确认分配角色", fmt.Sprintf("将为用户“%s”分配 %d 个角色，是否提交？", user.Name, len(roleIDs)), walk.MsgBoxYesNo|walk.MsgBoxIconQuestion) != walk.DlgCmdYes {
		return
	}
	ui.runAdminWrite("分配用户角色", func(ctx context.Context) error { return ui.session.Client.UpdateAdminUserRoles(ctx, user.ID, roleIDs) }, ui.loadAdminUsers)
}

func (ui *mainUI) toggleSelectedAdminUserStatus() {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	user, ok := ui.selectedAdminUser()
	if !ok {
		return
	}
	target := adminStatusTarget(user.Status)
	if target == "禁用" && strings.TrimSpace(user.Mobile) == strings.TrimSpace(ui.session.Profile.Mobile) {
		walk.MsgBox(ui.window, "不能禁用当前账号", "客户端不允许禁用当前登录账号，以免当前会话失去管理能力。", walk.MsgBoxIconWarning)
		return
	}
	if walk.MsgBox(ui.window, "确认变更用户状态", fmt.Sprintf("是否将用户“%s”从“%s”变更为“%s”？", user.Name, user.Status, target), walk.MsgBoxYesNo|walk.MsgBoxIconWarning) != walk.DlgCmdYes {
		return
	}
	ui.runAdminWrite("变更用户状态", func(ctx context.Context) error {
		return ui.session.Client.UpdateAdminUserStatus(ctx, []string{user.ID}, target)
	}, ui.loadAdminUsers)
}

func (ui *mainUI) resetSelectedAdminUserPassword() {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	user, ok := ui.selectedAdminUser()
	if !ok {
		return
	}
	var dlg *walk.Dialog
	var first, second *walk.LineEdit
	var info *walk.Label
	var apply *walk.PushButton
	password := ""
	accepted := false
	err := Dialog{AssignTo: &dlg, Title: "重置密码 - " + user.Name, MinSize: Size{Width: 500, Height: 300}, Size: Size{Width: 580, Height: 360}, Layout: VBox{Margins: Margins{Left: 16, Top: 16, Right: 16, Bottom: 14}, Spacing: 10}, Children: []Widget{
		GroupBox{Title: "新密码", Layout: Grid{Columns: 2, Margins: Margins{Left: 12, Top: 10, Right: 12, Bottom: 12}, Spacing: 8}, Children: []Widget{
			Label{Text: "新密码 *"}, LineEdit{AssignTo: &first, PasswordMode: true, CueBanner: "至少 6 位", Accessibility: Accessibility{Name: "用户新密码"}},
			Label{Text: "再次输入 *"}, LineEdit{AssignTo: &second, PasswordMode: true, CueBanner: "再次输入", Accessibility: Accessibility{Name: "确认用户新密码"}},
		}},
		Label{AssignTo: &info, Text: "密码重置后，请通知用户使用新密码登录。", TextColor: secondaryTextColor()},
		Composite{Layout: HBox{Spacing: 8}, Children: []Widget{HSpacer{}, PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }}, PushButton{AssignTo: &apply, Text: "确认重置"}}},
	}}.Create(ui.window)
	if err != nil {
		walk.MsgBox(ui.window, "无法重置密码", err.Error(), walk.MsgBoxIconError)
		return
	}
	apply.Clicked().Attach(func() {
		candidate := strings.TrimSpace(first.Text())
		if len([]rune(candidate)) < 6 {
			info.SetText("新密码至少需要 6 位。")
			first.SetFocus()
			return
		}
		if candidate != strings.TrimSpace(second.Text()) {
			info.SetText("两次输入的密码不一致。")
			second.SetFocus()
			return
		}
		password = candidate
		accepted = true
		dlg.Accept()
	})
	dlg.Run()
	if !accepted || password == "" {
		return
	}
	if walk.MsgBox(ui.window, "确认重置密码", "是否重置用户“"+user.Name+"”的密码？", walk.MsgBoxYesNo|walk.MsgBoxIconWarning) != walk.DlgCmdYes {
		return
	}
	ui.runAdminWrite("重置用户密码", func(ctx context.Context) error {
		return ui.session.Client.ResetAdminUserPassword(ctx, user.ID, password)
	}, nil)
}

func (ui *mainUI) addAdminDepartment() {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	request, ok := editAdminDepartmentDialog(ui.window, state.departments, nil)
	if !ok {
		return
	}
	ui.runAdminWrite("新增部门", func(ctx context.Context) error { return ui.session.Client.CreateAdminDepartment(ctx, request) }, ui.loadAdminReferences)
}

func (ui *mainUI) editSelectedAdminDepartment() {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	department, ok := ui.selectedAdminDepartment()
	if !ok {
		return
	}
	request, ok := editAdminDepartmentDialog(ui.window, state.departments, &department)
	if !ok {
		return
	}
	ui.runAdminWrite("编辑部门", func(ctx context.Context) error { return ui.session.Client.UpdateAdminDepartment(ctx, request) }, ui.loadAdminReferences)
}

func editAdminDepartmentDialog(owner walk.Form, departments []api.AdminDepartment, existing *api.AdminDepartment) (api.AdminDepartmentRequest, bool) {
	var result api.AdminDepartmentRequest
	excluded := map[string]bool{}
	if existing != nil {
		collectAdminDepartmentIDs(*existing, excluded)
	}
	parents := flattenAdminDepartmentOptions(departments, "", excluded)
	var dlg *walk.Dialog
	var nameEdit, codeEdit, sortEdit, remarkEdit *walk.LineEdit
	var parentCombo *walk.ComboBox
	var info *walk.Label
	var save *walk.PushButton
	title := "新增部门"
	if existing != nil {
		title = "编辑部门 - " + existing.Name
	}
	err := Dialog{AssignTo: &dlg, Title: title, MinSize: Size{Width: 540, Height: 400}, Size: Size{Width: 620, Height: 470}, Layout: VBox{Margins: Margins{Left: 16, Top: 16, Right: 16, Bottom: 14}, Spacing: 10}, Children: []Widget{
		GroupBox{Title: "部门资料", Layout: Grid{Columns: 2, Margins: Margins{Left: 12, Top: 10, Right: 12, Bottom: 12}, Spacing: 8}, Children: []Widget{
			Label{Text: "部门名称 *"}, LineEdit{AssignTo: &nameEdit, Accessibility: Accessibility{Name: "部门名称"}},
			Label{Text: "部门编码 *"}, LineEdit{AssignTo: &codeEdit, Accessibility: Accessibility{Name: "部门编码"}},
			Label{Text: "上级部门"}, ComboBox{AssignTo: &parentCombo, Model: optionLabels("无上级部门", parents), CurrentIndex: 0, Accessibility: Accessibility{Name: "上级部门"}},
			Label{Text: "排序 *"}, LineEdit{AssignTo: &sortEdit, Text: "0", CueBanner: "非负整数", Accessibility: Accessibility{Name: "部门排序"}},
			Label{Text: "备注"}, LineEdit{AssignTo: &remarkEdit, CueBanner: "可选", Accessibility: Accessibility{Name: "部门备注"}},
		}},
		Label{AssignTo: &info, Text: "编辑时不会提供当前部门及其下级作为上级选项。", TextColor: secondaryTextColor()},
		Composite{Layout: HBox{Spacing: 8}, Children: []Widget{HSpacer{}, PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }}, PushButton{AssignTo: &save, Text: "保存"}}},
	}}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "无法编辑部门", err.Error(), walk.MsgBoxIconError)
		return result, false
	}
	if existing != nil {
		nameEdit.SetText(existing.Name)
		codeEdit.SetText(existing.Code)
		sortEdit.SetText(fmt.Sprint(existing.SortID))
		remarkEdit.SetText(existing.Remark)
		parentCombo.SetCurrentIndex(optionIndexByID(parents, existing.ParentID))
	}
	accepted := false
	save.Clicked().Attach(func() {
		name := strings.TrimSpace(nameEdit.Text())
		if name == "" {
			info.SetText("部门名称不能为空。")
			nameEdit.SetFocus()
			return
		}
		code := strings.TrimSpace(codeEdit.Text())
		if code == "" {
			info.SetText("部门编码不能为空。")
			codeEdit.SetFocus()
			return
		}
		sortID, err := parseAdminSort(sortEdit.Text())
		if err != nil {
			info.SetText(err.Error())
			sortEdit.SetFocus()
			return
		}
		result = api.AdminDepartmentRequest{Name: name, Code: code, SortID: sortID, ParentID: selectedOptionID(parentCombo, parents), Remark: strings.TrimSpace(remarkEdit.Text())}
		if existing != nil {
			result.ID = existing.ID
		}
		accepted = true
		dlg.Accept()
	})
	dlg.Run()
	return result, accepted
}

func collectAdminDepartmentIDs(node api.AdminDepartment, target map[string]bool) {
	target[node.ID] = true
	for _, child := range node.Children {
		collectAdminDepartmentIDs(child, target)
	}
}

func (ui *mainUI) addAdminRole() {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	request, ok := editAdminRoleDialog(ui.window, state.roleList, nil)
	if !ok {
		return
	}
	ui.runAdminWrite("新增角色", func(ctx context.Context) error { return ui.session.Client.CreateAdminRole(ctx, request) }, func() { ui.loadAdminReferences(); state.rolePageNo = 1; ui.loadAdminRoles() })
}

func (ui *mainUI) editSelectedAdminRole() {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	role, ok := ui.selectedAdminRole()
	if !ok {
		return
	}
	request, ok := editAdminRoleDialog(ui.window, state.roleList, &role)
	if !ok {
		return
	}
	ui.runAdminWrite("编辑角色", func(ctx context.Context) error { return ui.session.Client.UpdateAdminRole(ctx, request) }, func() { ui.loadAdminReferences(); ui.loadAdminRoles() })
}

func editAdminRoleDialog(owner walk.Form, roles []api.AdminRole, existing *api.AdminRole) (api.AdminRoleRequest, bool) {
	var result api.AdminRoleRequest
	excluded := map[string]bool{}
	if existing != nil {
		collectAdminRoleDescendants(existing.ID, roles, excluded)
	}
	parents := make([]selectOption, 0, len(roles))
	for _, role := range roles {
		if !excluded[role.ID] {
			parents = append(parents, selectOption{ID: role.ID, Label: role.Name + "（" + role.Status + "）"})
		}
	}
	var dlg *walk.Dialog
	var nameEdit, remarkEdit *walk.LineEdit
	var parentCombo, statusCombo *walk.ComboBox
	var info *walk.Label
	var save *walk.PushButton
	title := "新增角色"
	if existing != nil {
		title = "编辑角色 - " + existing.Name
	}
	err := Dialog{AssignTo: &dlg, Title: title, MinSize: Size{Width: 540, Height: 350}, Size: Size{Width: 620, Height: 430}, Layout: VBox{Margins: Margins{Left: 16, Top: 16, Right: 16, Bottom: 14}, Spacing: 10}, Children: []Widget{
		GroupBox{Title: "角色资料", Layout: Grid{Columns: 2, Margins: Margins{Left: 12, Top: 10, Right: 12, Bottom: 12}, Spacing: 8}, Children: []Widget{
			Label{Text: "角色名称 *"}, LineEdit{AssignTo: &nameEdit, Accessibility: Accessibility{Name: "角色名称"}},
			Label{Text: "上级角色"}, ComboBox{AssignTo: &parentCombo, Model: optionLabels("无上级角色", parents), CurrentIndex: 0, Accessibility: Accessibility{Name: "上级角色"}},
			Label{Text: "状态 *"}, ComboBox{AssignTo: &statusCombo, Model: []string{"启用", "禁用"}, CurrentIndex: 0, Accessibility: Accessibility{Name: "角色状态"}},
			Label{Text: "备注"}, LineEdit{AssignTo: &remarkEdit, CueBanner: "可选", Accessibility: Accessibility{Name: "角色备注"}},
		}},
		Label{AssignTo: &info, Text: "保存角色资料不会同时修改菜单或 API 授权。", TextColor: secondaryTextColor()},
		Composite{Layout: HBox{Spacing: 8}, Children: []Widget{HSpacer{}, PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }}, PushButton{AssignTo: &save, Text: "保存"}}},
	}}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "无法编辑角色", err.Error(), walk.MsgBoxIconError)
		return result, false
	}
	if existing != nil {
		nameEdit.SetText(existing.Name)
		remarkEdit.SetText(existing.Remark)
		parentCombo.SetCurrentIndex(optionIndexByID(parents, existing.ParentID))
		if existing.Status == "禁用" {
			statusCombo.SetCurrentIndex(1)
		}
	}
	accepted := false
	save.Clicked().Attach(func() {
		name := strings.TrimSpace(nameEdit.Text())
		if name == "" {
			info.SetText("角色名称不能为空。")
			nameEdit.SetFocus()
			return
		}
		result = api.AdminRoleRequest{Name: name, ParentID: selectedOptionID(parentCombo, parents), Status: statusCombo.Text(), Remark: strings.TrimSpace(remarkEdit.Text())}
		if existing != nil {
			result.ID = existing.ID
		}
		accepted = true
		dlg.Accept()
	})
	dlg.Run()
	return result, accepted
}

func collectAdminRoleDescendants(rootID string, roles []api.AdminRole, target map[string]bool) {
	if target[rootID] {
		return
	}
	target[rootID] = true
	for _, role := range roles {
		if role.ParentID == rootID {
			collectAdminRoleDescendants(role.ID, roles, target)
		}
	}
}

func (ui *mainUI) toggleSelectedAdminRoleStatus() {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	role, ok := ui.selectedAdminRole()
	if !ok {
		return
	}
	target := adminStatusTarget(role.Status)
	if walk.MsgBox(ui.window, "确认变更角色状态", fmt.Sprintf("是否将角色“%s”从“%s”变更为“%s”？", role.Name, role.Status, target), walk.MsgBoxYesNo|walk.MsgBoxIconWarning) != walk.DlgCmdYes {
		return
	}
	ui.runAdminWrite("变更角色状态", func(ctx context.Context) error {
		return ui.session.Client.UpdateAdminRoleStatus(ctx, []string{role.ID}, target)
	}, func() { ui.loadAdminReferences(); ui.loadAdminRoles() })
}

func (ui *mainUI) assignSelectedAdminRoleMenus() { ui.assignSelectedAdminRoleCatalog("menu") }
func (ui *mainUI) assignSelectedAdminRoleAPIs()  { ui.assignSelectedAdminRoleCatalog("api") }

func (ui *mainUI) assignSelectedAdminRoleCatalog(kind string) {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	role, ok := ui.selectedAdminRole()
	if !ok {
		return
	}
	var options []adminCatalogOption
	label := "菜单"
	if kind == "menu" {
		options = flattenAdminMenuOptions(state.menus, "")
	} else {
		options = flattenAdminAPIOptions(state.apis, "")
		label = "API"
	}
	if len(options) == 0 {
		walk.MsgBox(ui.window, label+"目录未加载", "请先刷新系统管理数据。", walk.MsgBoxIconWarning)
		return
	}
	ui.setAdminBusy(true, "正在读取角色“"+role.Name+"”的"+label+"授权……")
	guardedGo(func() {
		var current []string
		var err error
		if kind == "menu" {
			current, err = ui.session.Client.AdminRoleMenuIDs(state.ctx, role.ID)
		} else {
			current, err = ui.session.Client.AdminRoleAPIIDs(state.ctx, role.ID)
		}
		if state.ctx.Err() != nil || state.closed.Load() {
			return
		}
		ui.window.Synchronize(func() {
			if state != ui.admin || state.closed.Load() {
				return
			}
			ui.setAdminBusy(false, "")
			if err != nil {
				state.info.SetText("读取角色" + label + "授权失败：" + requestFailureText(err))
				return
			}
			selected, accepted := editAdminRoleCatalogDialog(ui.window, role, label, options, current)
			if !accepted {
				return
			}
			ui.writeAdminRoleCatalog(role, kind, label, selected)
		})
	})
}

func editAdminRoleCatalogDialog(owner walk.Form, role api.AdminRole, label string, options []adminCatalogOption, current []string) ([]string, bool) {
	var dlg *walk.Dialog
	var list *walk.ListBox
	var info *walk.Label
	var apply *walk.PushButton
	var selected []string
	accepted := false
	err := Dialog{AssignTo: &dlg, Title: "分配" + label + " - " + role.Name, MinSize: Size{Width: 660, Height: 520}, Size: Size{Width: 780, Height: 660}, Layout: VBox{Margins: Margins{Left: 16, Top: 16, Right: 16, Bottom: 14}, Spacing: 10}, Children: []Widget{
		Label{Text: "角色：" + role.Name, Font: Font{Bold: true}},
		Label{Text: "目录按层级缩进展示；请同时保留访问路径所需的上级项目。", TextColor: secondaryTextColor()},
		ListBox{AssignTo: &list, Model: adminOptionLabels(options), MultiSelection: true, StretchFactor: 1, Accessibility: Accessibility{Name: "角色" + label + "授权多选列表"}},
		Label{AssignTo: &info, Text: fmt.Sprintf("当前已选 %d 项；服务端要求至少选择一项。", len(current)), TextColor: secondaryTextColor()},
		Composite{Layout: HBox{Spacing: 8}, Children: []Widget{HSpacer{}, PushButton{Text: "取消", OnClicked: func() { dlg.Cancel() }}, PushButton{AssignTo: &apply, Text: "核对并保存"}}},
	}}.Create(owner)
	if err != nil {
		walk.MsgBox(owner, "无法分配"+label, err.Error(), walk.MsgBoxIconError)
		return nil, false
	}
	list.SetSelectedIndexes(adminIndexesForIDs(current, options))
	apply.Clicked().Attach(func() {
		selected = selectedAdminCatalogIDs(list, options)
		if len(selected) == 0 {
			info.SetText("至少需要选择一项，现有接口不接受空授权列表。")
			list.SetFocus()
			return
		}
		added, removed := adminIDDiffCounts(current, selected)
		if walk.MsgBox(dlg, "核对"+label+"授权", fmt.Sprintf("角色：%s\r\n选择：%d 项\r\n新增：%d 项\r\n移除：%d 项\r\n\r\n是否提交到线上服务？", role.Name, len(selected), added, removed), walk.MsgBoxYesNo|walk.MsgBoxIconWarning) != walk.DlgCmdYes {
			return
		}
		accepted = true
		dlg.Accept()
	})
	dlg.Run()
	return selected, accepted
}

func adminIDDiffCounts(before, after []string) (added, removed int) {
	beforeSet := make(map[string]bool, len(before))
	afterSet := make(map[string]bool, len(after))
	for _, id := range before {
		beforeSet[strings.TrimSpace(id)] = true
	}
	for _, id := range after {
		afterSet[strings.TrimSpace(id)] = true
	}
	for id := range afterSet {
		if id != "" && !beforeSet[id] {
			added++
		}
	}
	for id := range beforeSet {
		if id != "" && !afterSet[id] {
			removed++
		}
	}
	return
}

func (ui *mainUI) writeAdminRoleCatalog(role api.AdminRole, kind, label string, selected []string) {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	ui.setAdminBusy(true, "正在保存角色“"+role.Name+"”的"+label+"授权并回读复核……")
	guardedGo(func() {
		var writeErr error
		if kind == "menu" {
			writeErr = ui.session.Client.SetAdminRoleMenuIDs(state.ctx, role.ID, selected)
		} else {
			writeErr = ui.session.Client.SetAdminRoleAPIIDs(state.ctx, role.ID, selected)
		}
		writeApplied := writeErr == nil
		var verified []string
		var verifyErr error
		if writeApplied {
			if kind == "menu" {
				verified, verifyErr = ui.session.Client.AdminRoleMenuIDs(state.ctx, role.ID)
			} else {
				verified, verifyErr = ui.session.Client.AdminRoleAPIIDs(state.ctx, role.ID)
			}
			if verifyErr == nil && !equalAdminIDSet(selected, verified) {
				verifyErr = fmt.Errorf("回读结果与提交内容不一致")
			}
		}
		if state.ctx.Err() != nil || state.closed.Load() {
			return
		}
		ui.window.Synchronize(func() {
			if state != ui.admin || state.closed.Load() {
				return
			}
			ui.setAdminBusy(false, "")
			if writeErr != nil {
				state.info.SetText("角色" + label + "授权失败：" + requestFailureText(writeErr) + "。写操作不会自动重试。")
				return
			}
			if verifyErr != nil {
				state.info.SetText("角色" + label + "授权已返回成功，但回读复核失败：" + verifyErr.Error() + "。请勿立即重复提交，先刷新后核对。")
				walk.MsgBox(ui.window, "授权回读复核失败", state.info.Text(), walk.MsgBoxIconWarning)
				return
			}
			state.info.SetText(fmt.Sprintf("角色“%s”的%s授权已保存并回读复核，共 %d 项。", role.Name, label, len(verified)))
		})
	})
}
