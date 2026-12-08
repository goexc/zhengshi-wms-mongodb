package ui

import (
	"context"
	"fmt"
	"strconv"
	"strings"
	"time"

	"github.com/lxn/walk"

	"zhengshi-wms-windowsapp/internal/api"
)

func formatAdminTime(value int64) string {
	if value <= 0 {
		return ""
	}
	return time.Unix(value, 0).In(businessLocation()).Format("2006-01-02 15:04")
}

func flattenAdminDepartmentRows(nodes []api.AdminDepartment, parentName, prefix string) []adminDepartmentRow {
	var rows []adminDepartmentRow
	for _, node := range nodes {
		rows = append(rows, adminDepartmentRow{Name: prefix + node.Name, Code: node.Code, Parent: parentName, Sort: fmt.Sprint(node.SortID), Remark: node.Remark})
		rows = append(rows, flattenAdminDepartmentRows(node.Children, node.Name, prefix+"    ")...)
	}
	return rows
}

func flattenAdminDepartmentOptions(nodes []api.AdminDepartment, prefix string, excluded map[string]bool) []selectOption {
	var result []selectOption
	for _, node := range nodes {
		if excluded[node.ID] {
			continue
		}
		result = append(result, selectOption{ID: node.ID, Label: prefix + node.Name})
		result = append(result, flattenAdminDepartmentOptions(node.Children, prefix+"    ", excluded)...)
	}
	return result
}

func flattenAdminMenuRows(nodes []api.AdminMenu, prefix string) []adminMenuRow {
	var rows []adminMenuRow
	for _, node := range nodes {
		title := strings.TrimSpace(node.Meta.Title)
		if title == "" {
			title = strings.TrimSpace(node.Name)
		}
		kind := "菜单"
		if node.Type == 2 {
			kind = "按钮"
		}
		rows = append(rows, adminMenuRow{Title: prefix + title, Kind: kind, Path: node.Path, Perms: node.Meta.Perms, Sort: fmt.Sprint(node.SortID)})
		rows = append(rows, flattenAdminMenuRows(node.Children, prefix+"    ")...)
	}
	return rows
}

func flattenAdminAPIRows(nodes []api.AdminAPI, prefix string) []adminAPIRow {
	var rows []adminAPIRow
	for _, node := range nodes {
		kind := "模块"
		if node.Type == 2 {
			kind = "API"
		}
		rows = append(rows, adminAPIRow{Name: prefix + node.Name, Kind: kind, Method: node.Method, URI: node.URI, Sort: fmt.Sprint(node.SortID)})
		rows = append(rows, flattenAdminAPIRows(node.Children, prefix+"    ")...)
	}
	return rows
}

func flattenAdminMenuOptions(nodes []api.AdminMenu, prefix string) []adminCatalogOption {
	var result []adminCatalogOption
	for _, node := range nodes {
		title := strings.TrimSpace(node.Meta.Title)
		if title == "" {
			title = strings.TrimSpace(node.Name)
		}
		label := prefix + title
		if node.Type == 2 && node.Meta.Perms != "" {
			label += "  [" + node.Meta.Perms + "]"
		}
		result = append(result, adminCatalogOption{ID: node.ID, Label: label})
		result = append(result, flattenAdminMenuOptions(node.Children, prefix+"    ")...)
	}
	return result
}

func flattenAdminAPIOptions(nodes []api.AdminAPI, prefix string) []adminCatalogOption {
	var result []adminCatalogOption
	for _, node := range nodes {
		label := prefix + node.Name
		if node.Type == 2 {
			label += "  [" + strings.TrimSpace(node.Method+" "+node.URI) + "]"
		}
		result = append(result, adminCatalogOption{ID: node.ID, Label: label})
		result = append(result, flattenAdminAPIOptions(node.Children, prefix+"    ")...)
	}
	return result
}

func resetAdminPageNumber(current *int) { *current = 1 }

func (ui *mainUI) resetAdminUsers() {
	state := ui.admin
	if state == nil {
		return
	}
	state.userName.SetText("")
	state.userMobile.SetText("")
	resetAdminPageNumber(&state.userPageNo)
	ui.loadAdminUsers()
}

func (ui *mainUI) resetAdminRoles() {
	state := ui.admin
	if state == nil {
		return
	}
	state.roleName.SetText("")
	resetAdminPageNumber(&state.rolePageNo)
	ui.loadAdminRoles()
}

func (ui *mainUI) selectedAdminUser() (api.AdminUser, bool) {
	state := ui.admin
	if state == nil || state.userTable == nil {
		return api.AdminUser{}, false
	}
	index := state.userTable.CurrentIndex()
	if index < 0 || index >= len(state.users) {
		walk.MsgBox(ui.window, "请选择用户", "请先选择一位系统用户。", walk.MsgBoxIconInformation)
		return api.AdminUser{}, false
	}
	return state.users[index], true
}

func (ui *mainUI) selectedAdminDepartment() (api.AdminDepartment, bool) {
	state := ui.admin
	if state == nil || state.departmentTable == nil {
		return api.AdminDepartment{}, false
	}
	index := state.departmentTable.CurrentIndex()
	flat := flattenAdminDepartments(state.departments)
	if index < 0 || index >= len(flat) {
		walk.MsgBox(ui.window, "请选择部门", "请先选择一个部门。", walk.MsgBoxIconInformation)
		return api.AdminDepartment{}, false
	}
	return flat[index], true
}

func flattenAdminDepartments(nodes []api.AdminDepartment) []api.AdminDepartment {
	var result []api.AdminDepartment
	for _, node := range nodes {
		result = append(result, node)
		result = append(result, flattenAdminDepartments(node.Children)...)
	}
	return result
}

func (ui *mainUI) selectedAdminRole() (api.AdminRole, bool) {
	state := ui.admin
	if state == nil || state.roleTable == nil {
		return api.AdminRole{}, false
	}
	index := state.roleTable.CurrentIndex()
	if index < 0 || index >= len(state.roles) {
		walk.MsgBox(ui.window, "请选择角色", "请先选择一个系统角色。", walk.MsgBoxIconInformation)
		return api.AdminRole{}, false
	}
	return state.roles[index], true
}

func (ui *mainUI) updateAdminUserActions() {
	state := ui.admin
	if state == nil || state.userEdit == nil {
		return
	}
	index := -1
	if state.userTable != nil {
		index = state.userTable.CurrentIndex()
	}
	enabled := !state.busy && index >= 0 && index < len(state.users) && state.users[index].Status != "删除"
	for _, button := range []*walk.PushButton{state.userEdit, state.userRoles, state.userStatus, state.userPass} {
		button.SetEnabled(enabled)
	}
}

func (ui *mainUI) updateAdminDepartmentActions() {
	state := ui.admin
	if state == nil || state.departmentEdit == nil {
		return
	}
	index := -1
	if state.departmentTable != nil {
		index = state.departmentTable.CurrentIndex()
	}
	state.departmentEdit.SetEnabled(!state.busy && index >= 0 && index < len(state.departmentRows))
}

func (ui *mainUI) updateAdminRoleActions() {
	state := ui.admin
	if state == nil || state.roleEdit == nil {
		return
	}
	index := -1
	if state.roleTable != nil {
		index = state.roleTable.CurrentIndex()
	}
	enabled := !state.busy && index >= 0 && index < len(state.roles) && state.roles[index].Status != "删除"
	for _, button := range []*walk.PushButton{state.roleEdit, state.roleState, state.roleMenus, state.roleAPIs} {
		button.SetEnabled(enabled)
	}
}

func (ui *mainUI) setAdminBusy(busy bool, message string) {
	state := ui.admin
	if state == nil {
		return
	}
	state.busy = busy
	if message != "" {
		state.info.SetText(message)
	}
	for _, button := range []*walk.PushButton{state.refresh, state.userQuery, state.userReset, state.userAdd, state.departmentAdd, state.roleQuery, state.roleReset, state.roleAdd} {
		if button != nil {
			button.SetEnabled(!busy)
		}
	}
	ui.updateAdminUserActions()
	ui.updateAdminDepartmentActions()
	ui.updateAdminRoleActions()
}

func (ui *mainUI) runAdminWrite(label string, write func(context.Context) error, after func()) {
	state := ui.admin
	if state == nil || state.busy {
		return
	}
	ui.setAdminBusy(true, label+"正在提交到线上服务……")
	guardedGo(func() {
		err := write(state.ctx)
		if state.ctx.Err() != nil || state.closed.Load() {
			return
		}
		ui.window.Synchronize(func() {
			if state != ui.admin || state.closed.Load() {
				return
			}
			ui.setAdminBusy(false, "")
			if err != nil {
				state.info.SetText(label + "失败：" + requestFailureText(err) + "。写操作不会自动重试。")
				return
			}
			state.info.SetText(label + "已提交成功，正在回读列表复核。")
			if after != nil {
				after()
			}
		})
	})
}

func adminOptionLabels(options []adminCatalogOption) []string {
	labels := make([]string, len(options))
	for index := range options {
		labels[index] = options[index].Label
	}
	return labels
}

func selectedAdminCatalogIDs(list *walk.ListBox, options []adminCatalogOption) []string {
	indexes := list.SelectedIndexes()
	result := make([]string, 0, len(indexes))
	for _, index := range indexes {
		if index >= 0 && index < len(options) {
			result = append(result, options[index].ID)
		}
	}
	return result
}

func selectedAdminOptionIDs(list *walk.ListBox, options []api.AdminRole) []string {
	indexes := list.SelectedIndexes()
	result := make([]string, 0, len(indexes))
	for _, index := range indexes {
		if index >= 0 && index < len(options) {
			result = append(result, options[index].ID)
		}
	}
	return result
}

func adminIndexesForIDs(ids []string, options []adminCatalogOption) []int {
	wanted := make(map[string]bool, len(ids))
	for _, id := range ids {
		wanted[strings.TrimSpace(id)] = true
	}
	var result []int
	for index, option := range options {
		if wanted[option.ID] {
			result = append(result, index)
		}
	}
	return result
}

func equalAdminIDSet(left, right []string) bool {
	leftSet := make(map[string]bool, len(left))
	for _, id := range left {
		if id = strings.TrimSpace(id); id != "" {
			leftSet[id] = true
		}
	}
	rightSet := make(map[string]bool, len(right))
	for _, id := range right {
		if id = strings.TrimSpace(id); id != "" {
			rightSet[id] = true
		}
	}
	if len(leftSet) != len(rightSet) {
		return false
	}
	for id := range leftSet {
		if !rightSet[id] {
			return false
		}
	}
	return true
}

func adminStatusTarget(current string) string {
	if strings.TrimSpace(current) == "启用" {
		return "禁用"
	}
	return "启用"
}

func parseAdminSort(text string) (int64, error) {
	value, err := strconv.ParseInt(strings.TrimSpace(text), 10, 64)
	if err != nil || value < 0 {
		return 0, fmt.Errorf("排序必须是大于或等于 0 的整数")
	}
	return value, nil
}
