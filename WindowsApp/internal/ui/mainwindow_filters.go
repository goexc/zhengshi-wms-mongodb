package ui

import (
	"context"
	"fmt"
	"strings"

	"github.com/lxn/walk"

	"zhengshi-wms-windowsapp/internal/api"
)

type selectOption struct {
	ID    string
	Label string
}

type masterDataLoadState struct {
	categoryReady    bool
	categoryFailed   bool
	categoryLoading  bool
	warehouseReady   bool
	warehouseFailed  bool
	warehouseLoading bool
	supplierReady    bool
	supplierFailed   bool
	supplierLoading  bool
	customerReady    bool
	customerFailed   bool
	customerLoading  bool
}

func (ui *mainUI) loadFilterOptions() {
	loadCategories := ui.materialCategory != nil && (!ui.categoryReady || ui.categoryFailed) && !ui.categoryLoading
	loadWarehouses := ui.inventoryWarehouse != nil && (!ui.warehouseReady || ui.warehouseFailed) && !ui.warehouseLoading
	loadSuppliers := ui.inboundSupplier != nil && (!ui.supplierReady || ui.supplierFailed) && !ui.supplierLoading
	loadCustomers := ui.inboundCustomer != nil && (!ui.customerReady || ui.customerFailed) && !ui.customerLoading
	if !loadCategories && !loadWarehouses && !loadSuppliers && !loadCustomers {
		return
	}
	ui.categoryLoading = ui.categoryLoading || loadCategories
	ui.warehouseLoading = ui.warehouseLoading || loadWarehouses
	ui.supplierLoading = ui.supplierLoading || loadSuppliers
	ui.customerLoading = ui.customerLoading || loadCustomers
	guardedGo(func() {
		var (
			categories  []api.MaterialCategory
			warehouses  []api.WarehouseNode
			suppliers   []api.Supplier
			customers   []api.Customer
			errorLabels []string
			categoryOK  = !loadCategories
			warehouseOK = !loadWarehouses
			supplierOK  = !loadSuppliers
			customerOK  = !loadCustomers
		)

		if loadCategories {
			var err error
			categories, err = ui.session.Client.MaterialCategories(context.Background())
			categoryOK = err == nil
			if err != nil {
				errorLabels = append(errorLabels, "物料分类")
			}
		}
		if loadWarehouses {
			var err error
			warehouses, err = ui.session.Client.WarehouseTree(context.Background())
			warehouseOK = err == nil
			if err != nil {
				errorLabels = append(errorLabels, "仓库位置")
			}
		}
		if loadSuppliers {
			var err error
			suppliers, err = ui.session.Client.Suppliers(context.Background())
			supplierOK = err == nil
			if err != nil {
				errorLabels = append(errorLabels, "供应商")
			}
		}
		if loadCustomers {
			var err error
			customers, err = ui.session.Client.Customers(context.Background())
			customerOK = err == nil
			if err != nil {
				errorLabels = append(errorLabels, "客户")
			}
		}

		ui.window.Synchronize(func() {
			if loadCategories {
				ui.categoryLoading = false
				ui.categoryReady = true
				ui.categoryFailed = !categoryOK
				if categoryOK {
					ui.materialCategoryOptions = flattenCategoryOptions(categories, "")
				}
				ui.applyMaterialCategoryOptions()
			}
			if loadWarehouses {
				ui.warehouseLoading = false
				ui.warehouseReady = true
				ui.warehouseFailed = !warehouseOK
				if warehouseOK {
					ui.inventoryWarehouseNodes = warehouses
				}
				ui.applyWarehouseOptions()
			}
			if loadSuppliers {
				ui.supplierLoading = false
				ui.supplierReady = true
				ui.supplierFailed = !supplierOK
				if supplierOK {
					ui.inboundSupplierOptions = make([]selectOption, 0, len(suppliers))
					for _, supplier := range suppliers {
						optionLabel := supplier.Name
						if supplier.Code != "" {
							optionLabel += " · " + supplier.Code
						}
						ui.inboundSupplierOptions = append(ui.inboundSupplierOptions, selectOption{ID: supplier.ID, Label: optionLabel})
					}
				}
				ui.applySupplierOptions()
			}
			if loadCustomers {
				ui.customerLoading = false
				ui.customerReady = true
				ui.customerFailed = !customerOK
				if customerOK {
					ui.inboundCustomerOptions = make([]selectOption, 0, len(customers))
					for _, customer := range customers {
						ui.inboundCustomerOptions = append(ui.inboundCustomerOptions, selectOption{
							ID: customer.ID, Label: businessOptionLabel(customer.Name, customer.Code),
						})
					}
				}
				ui.applyCustomerOptions()
			}
			if len(errorLabels) == 0 {
				ui.status.SetText(fmt.Sprintf("已连接线上 API · 当前页面筛选选项已就绪 · v%s", clientVersion))
				ui.status.SetTextColor(successTextColor())
			} else {
				ui.status.SetText("已连接线上 API · 以下筛选选项加载失败，可在当前页刷新重试：" + strings.Join(errorLabels, "、"))
				ui.status.SetTextColor(warningTextColor())
			}
		})
	})
}

func flattenCategoryOptions(categories []api.MaterialCategory, parent string) []selectOption {
	result := make([]selectOption, 0)
	for _, category := range categories {
		label := category.Name
		if parent != "" {
			label = parent + " / " + category.Name
		}
		result = append(result, selectOption{ID: category.ID, Label: label})
		result = append(result, flattenCategoryOptions(category.Children, label)...)
	}
	return result
}

func optionLabels(allLabel string, options []selectOption) []string {
	labels := make([]string, 1, len(options)+1)
	labels[0] = allLabel
	for _, option := range options {
		labels = append(labels, option.Label)
	}
	return labels
}

func nodeLabels(allLabel string, nodes []api.WarehouseNode) []string {
	labels := make([]string, 1, len(nodes)+1)
	labels[0] = allLabel
	for _, node := range nodes {
		labels = append(labels, node.Name)
	}
	return labels
}

func selectedOptionID(combo *walk.ComboBox, options []selectOption) string {
	if combo == nil {
		return ""
	}
	index := combo.CurrentIndex() - 1
	if index < 0 || index >= len(options) {
		return ""
	}
	return options[index].ID
}

func selectedNodeID(combo *walk.ComboBox, nodes []api.WarehouseNode) string {
	if combo == nil {
		return ""
	}
	index := combo.CurrentIndex() - 1
	if index < 0 || index >= len(nodes) {
		return ""
	}
	return nodes[index].ID
}

func selectedNodeChildren(combo *walk.ComboBox, nodes []api.WarehouseNode) []api.WarehouseNode {
	if combo == nil {
		return nil
	}
	index := combo.CurrentIndex() - 1
	if index < 0 || index >= len(nodes) {
		return nil
	}
	return nodes[index].Children
}

func selectedPageSize(combo *walk.ComboBox) int {
	if combo == nil {
		return 20
	}
	index := combo.CurrentIndex()
	if index < 0 || index >= len(pageSizes) {
		return 20
	}
	return pageSizes[index]
}
