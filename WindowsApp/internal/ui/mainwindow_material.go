package ui

import (
	"context"
	"fmt"

	"github.com/lxn/walk"
	. "github.com/lxn/walk/declarative"

	"zhengshi-wms-windowsapp/internal/api"
	"zhengshi-wms-windowsapp/internal/config"
)

type materialRow struct {
	Category      string
	Name          string
	Model         string
	HasDrawing    string
	Material      string
	Specification string
	Surface       string
	Strength      string
	SafeQuantity  string
	Detail        api.Material
}

type materialListState struct {
	materialCategory         *walk.ComboBox
	materialName             *walk.LineEdit
	materialModel            *walk.LineEdit
	materialSpecification    *walk.LineEdit
	materialMaterial         *walk.LineEdit
	materialSurfaceTreatment *walk.LineEdit
	materialStrengthGrade    *walk.LineEdit
	materialTable            *walk.TableView
	materialInfo             *walk.Label
	materialQuery            *walk.PushButton
	materialReset            *walk.PushButton
	materialAdd              *walk.PushButton
	materialEdit             *walk.PushButton
	materialCategoryManage   *walk.PushButton
	materialPrev             *walk.PushButton
	materialNext             *walk.PushButton
	materialSize             *walk.ComboBox
	materialCategoryOptions  []selectOption
	materialRows             []materialRow
	materialPage             int
	materialTotal            int64
	materialGeneration       int
	materialCancel           context.CancelFunc
}

func (ui *mainUI) materialPageWidget() TabPage {
	return TabPage{
		AssignTo: &ui.materialTab,
		Title:    closableTabTitle("物料中心"),
		Layout:   VBox{Margins: Margins{Left: 14, Top: 14, Right: 14, Bottom: 12}, Spacing: 10},
		Children: []Widget{
			Label{Text: "物料中心", Font: Font{Family: "Microsoft YaHei UI", PointSize: 15, Bold: true}},
			Label{Text: "查询和维护物料资料；价格变更继续通过现有报价与核价流程完成。", TextColor: secondaryTextColor()},
			GroupBox{
				Title:  "筛选条件",
				Layout: Grid{Columns: 8, Margins: Margins{Left: 14, Top: 12, Right: 14, Bottom: 14}, Spacing: 8},
				Children: []Widget{
					Label{Text: "物料分类"},
					ComboBox{AssignTo: &ui.materialCategory, Model: []string{"全部分类（正在加载）"}, CurrentIndex: 0, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料分类筛选"}},
					Label{Text: "物料名称"},
					LineEdit{AssignTo: &ui.materialName, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料名称筛选"}},
					Label{Text: "型号"},
					LineEdit{AssignTo: &ui.materialModel, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料型号筛选"}},
					Label{Text: "规格"},
					LineEdit{AssignTo: &ui.materialSpecification, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料规格筛选"}},
					Label{Text: "材质"},
					LineEdit{AssignTo: &ui.materialMaterial, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料材质筛选"}},
					Label{Text: "表面处理"},
					LineEdit{AssignTo: &ui.materialSurfaceTreatment, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料表面处理筛选"}},
					Label{Text: "强度等级"},
					LineEdit{AssignTo: &ui.materialStrengthGrade, MinSize: Size{Width: 180, Height: 28}, Accessibility: Accessibility{Name: "物料强度等级筛选"}},
					HSpacer{ColumnSpan: 2},
					Composite{
						ColumnSpan: 8,
						Layout:     HBox{Spacing: 8},
						Children: []Widget{
							HSpacer{},
							PushButton{AssignTo: &ui.materialReset, Text: "重置", MinSize: Size{Width: 88, Height: 30}, OnClicked: ui.resetMaterialFilters},
							PushButton{AssignTo: &ui.materialQuery, Text: "查询", MinSize: Size{Width: 96, Height: 30}, OnClicked: func() {
								ui.materialPage = 1
								ui.loadMaterials()
							}},
						},
					},
				},
			},
			Label{
				Text:          "提示：双击物料行，或选中后按 Enter，查看图纸与物料信息。",
				TextColor:     secondaryTextColor(),
				Accessibility: Accessibility{Name: "物料详情操作提示"},
			},
			Composite{Layout: HBox{Spacing: 8}, Children: []Widget{
				PushButton{AssignTo: &ui.materialAdd, Text: "新增物料", Visible: hasButton(ui.session.Perms.Buttons, "material:material:add"), MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.newMaterial},
				PushButton{AssignTo: &ui.materialEdit, Text: "编辑当前物料", Visible: hasButton(ui.session.Perms.Buttons, "material:material:edit"), Enabled: false, MinSize: Size{Width: 112, Height: 30}, OnClicked: ui.editSelectedMaterial},
				PushButton{AssignTo: &ui.materialCategoryManage, Text: "物料分类", Visible: hasMenuPath(ui.session.Perms.Menus, "/material/category") && hasButton(ui.session.Perms.Buttons, "material:category:list"), MinSize: Size{Width: 92, Height: 30}, OnClicked: ui.openMaterialCategoryPage},
				HSpacer{},
				Label{Text: "不提供物料、分类和价格删除。", TextColor: secondaryTextColor()},
			}},
			TableView{
				AssignTo:              &ui.materialTable,
				AlternatingRowBG:      true,
				ColumnsOrderable:      true,
				StretchFactor:         1,
				ToolTipText:           "双击物料行，或选中后按 Enter，查看图纸与物料信息",
				Accessibility:         Accessibility{Name: "物料查询结果表格", Description: "包含图纸状态；激活当前行可查看详情"},
				OnCurrentIndexChanged: ui.updateMaterialActionButtons,
				OnItemActivated:       ui.showMaterialDetail,
				Columns: []TableViewColumn{
					{Title: "分类", DataMember: "Category", Width: 100},
					{Title: "名称", DataMember: "Name", Width: 190},
					{Title: "型号", DataMember: "Model", Width: 130},
					{Title: "图纸", DataMember: "HasDrawing", Width: 56, Alignment: AlignCenter},
					{Title: "材质", DataMember: "Material", Width: 100},
					{Title: "规格", DataMember: "Specification", Width: 140},
					{Title: "表面处理", DataMember: "Surface", Width: 100},
					{Title: "强度", DataMember: "Strength", Width: 90},
					{Title: "安全库存", DataMember: "SafeQuantity", Width: 100},
				},
			},
			Composite{
				Layout: HBox{},
				Children: []Widget{
					Label{AssignTo: &ui.materialInfo, Text: "尚未加载"},
					HSpacer{},
					Label{Text: "每页"},
					ComboBox{AssignTo: &ui.materialSize, Model: pageSizeLabels, CurrentIndex: ui.initialPageSizeIndex("material", len(pageSizeLabels)), MinSize: Size{Width: 92}, OnCurrentIndexChanged: func() {
						if ui.window != nil && ui.materialSize != nil && ui.materialSize.CurrentIndex() >= 0 {
							ui.materialPage = 1
							ui.loadMaterials()
						}
					}},
					PushButton{AssignTo: &ui.materialPrev, Text: "上一页", OnClicked: func() {
						if ui.materialPage > 1 {
							ui.materialPage--
							ui.loadMaterials()
						}
					}},
					PushButton{AssignTo: &ui.materialNext, Text: "下一页", OnClicked: func() { ui.materialPage++; ui.loadMaterials() }},
					PushButton{Text: "跳转页", Accessibility: Accessibility{Name: "跳转到指定物料结果页"}, OnClicked: func() {
						if page, ok := promptPageNumber(ui.window, ui.materialPage, ui.materialTotal, selectedPageSize(ui.materialSize)); ok {
							ui.materialPage = page
							ui.loadMaterials()
						}
					}},
				},
			},
		},
	}
}

func (ui *mainUI) resetMaterialFilters() {
	ui.materialCategory.SetCurrentIndex(0)
	ui.materialName.SetText("")
	ui.materialModel.SetText("")
	ui.materialSpecification.SetText("")
	ui.materialMaterial.SetText("")
	ui.materialSurfaceTreatment.SetText("")
	ui.materialStrengthGrade.SetText("")
	ui.materialPage = 1
	ui.loadMaterials()
}

func (ui *mainUI) showMaterialDetail() {
	if ui.materialTable == nil {
		return
	}
	index := ui.materialTable.CurrentIndex()
	if index < 0 || index >= len(ui.materialRows) {
		return
	}
	ShowMaterialDetail(ui.window, ui.session.Client, config.ImageBaseURL(), ui.materialRows[index].Detail)
}

func (ui *mainUI) loadMaterials() {
	if ui.materialName == nil || ui.materialTable == nil {
		return
	}
	if ui.materialCancel != nil {
		ui.materialCancel()
	}
	ctx, cancel := context.WithCancel(context.Background())
	ui.materialCancel = cancel
	page := ui.materialPage
	size := selectedPageSize(ui.materialSize)
	ui.materialGeneration++
	generation := ui.materialGeneration
	filters := api.MaterialFilters{
		CategoryID:       selectedOptionID(ui.materialCategory, ui.materialCategoryOptions),
		Name:             ui.materialName.Text(),
		Model:            ui.materialModel.Text(),
		Specification:    ui.materialSpecification.Text(),
		Material:         ui.materialMaterial.Text(),
		SurfaceTreatment: ui.materialSurfaceTreatment.Text(),
		StrengthGrade:    ui.materialStrengthGrade.Text(),
	}
	ui.materialInfo.SetText("正在加载线上物料数据……")
	ui.materialPrev.SetEnabled(false)
	ui.materialNext.SetEnabled(false)
	ui.materialQuery.SetEnabled(false)
	ui.materialReset.SetEnabled(false)
	guardedGo(func() {
		result, err := ui.session.Client.Materials(ctx, page, size, filters)
		if ctx.Err() != nil {
			return
		}
		ui.window.Synchronize(func() {
			if generation != ui.materialGeneration || ui.materialTable == nil {
				return
			}
			ui.materialQuery.SetEnabled(true)
			ui.materialReset.SetEnabled(true)
			if err != nil {
				ui.materialInfo.SetText(requestFailureText(err))
				return
			}
			rows := make([]materialRow, 0, len(result.List))
			for _, item := range result.List {
				rows = append(rows, materialRow{
					Category: item.CategoryName, Name: item.Name, Model: item.Model,
					HasDrawing: materialDrawingStatus(item),
					Material:   item.Material, Specification: item.Specification,
					Surface: item.SurfaceTreatment, Strength: item.StrengthGrade,
					SafeQuantity: fmt.Sprintf("%g %s", item.Quantity, item.Unit), Detail: item,
				})
			}
			ui.materialRows = rows
			if modelErr := ui.materialTable.SetModel(ui.materialRows); modelErr != nil {
				ui.materialRows = nil
				ui.materialInfo.SetText("表格数据错误：" + modelErr.Error())
				return
			}
			ui.materialTotal = result.Total
			ui.materialInfo.SetText(fmt.Sprintf("第 %d 页 | 本页 %d 条 | 共 %d 条", page, len(rows), result.Total))
			ui.materialPrev.SetEnabled(page > 1)
			ui.materialNext.SetEnabled(int64(page*size) < result.Total)
		})
	})
}
