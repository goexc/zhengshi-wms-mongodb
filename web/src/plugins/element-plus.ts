import type { App, Component, Plugin } from "vue";
import {
  ElAlert,
  ElBadge,
  ElBreadcrumb,
  ElBreadcrumbItem,
  ElButton,
  ElButtonGroup,
  ElCard,
  ElCascader,
  ElCheckTag,
  ElCheckbox,
  ElCheckboxGroup,
  ElCol,
  ElCollapse,
  ElCollapseItem,
  ElColorPicker,
  ElConfigProvider,
  ElDatePicker,
  ElDescriptions,
  ElDescriptionsItem,
  ElDialog,
  ElDivider,
  ElDrawer,
  ElDropdown,
  ElDropdownItem,
  ElDropdownMenu,
  ElEmpty,
  ElForm,
  ElFormItem,
  ElIcon,
  ElImage,
  ElInput,
  ElInputNumber,
  ElLink,
  ElLoading,
  ElMenu,
  ElMenuItem,
  ElMessage,
  ElMessageBox,
  ElNotification,
  ElOption,
  ElPagination,
  ElPopconfirm,
  ElPopover,
  ElProgress,
  ElRadio,
  ElRadioButton,
  ElRadioGroup,
  ElResult,
  ElRow,
  ElScrollbar,
  ElSelect,
  ElStep,
  ElSteps,
  ElSubMenu,
  ElSwitch,
  ElTabPane,
  ElTable,
  ElTableColumn,
  ElTabs,
  ElTag,
  ElText,
  ElTooltip,
  ElTree,
  ElTreeSelect,
  ElUpload,
} from "element-plus";
import { Lock, User } from "@element-plus/icons-vue";

// 按需引入样式（仅包含项目实际使用的 Element Plus 组件与暗黑模式变量）
import "element-plus/es/components/base/style/css";
import "element-plus/es/components/alert/style/css";
import "element-plus/es/components/badge/style/css";
import "element-plus/es/components/breadcrumb/style/css";
import "element-plus/es/components/breadcrumb-item/style/css";
import "element-plus/es/components/button/style/css";
import "element-plus/es/components/button-group/style/css";
import "element-plus/es/components/card/style/css";
import "element-plus/es/components/cascader/style/css";
import "element-plus/es/components/check-tag/style/css";
import "element-plus/es/components/checkbox/style/css";
import "element-plus/es/components/checkbox-group/style/css";
import "element-plus/es/components/col/style/css";
import "element-plus/es/components/collapse/style/css";
import "element-plus/es/components/collapse-item/style/css";
import "element-plus/es/components/color-picker/style/css";
import "element-plus/es/components/config-provider/style/css";
import "element-plus/es/components/date-picker/style/css";
import "element-plus/es/components/descriptions/style/css";
import "element-plus/es/components/descriptions-item/style/css";
import "element-plus/es/components/dialog/style/css";
import "element-plus/es/components/divider/style/css";
import "element-plus/es/components/drawer/style/css";
import "element-plus/es/components/dropdown/style/css";
import "element-plus/es/components/dropdown-item/style/css";
import "element-plus/es/components/dropdown-menu/style/css";
import "element-plus/es/components/empty/style/css";
import "element-plus/es/components/form/style/css";
import "element-plus/es/components/form-item/style/css";
import "element-plus/es/components/icon/style/css";
import "element-plus/es/components/image/style/css";
import "element-plus/es/components/input/style/css";
import "element-plus/es/components/input-number/style/css";
import "element-plus/es/components/link/style/css";
import "element-plus/es/components/loading/style/css";
import "element-plus/es/components/menu/style/css";
import "element-plus/es/components/menu-item/style/css";
import "element-plus/es/components/message/style/css";
import "element-plus/es/components/message-box/style/css";
import "element-plus/es/components/notification/style/css";
import "element-plus/es/components/option/style/css";
import "element-plus/es/components/pagination/style/css";
import "element-plus/es/components/popconfirm/style/css";
import "element-plus/es/components/popover/style/css";
import "element-plus/es/components/progress/style/css";
import "element-plus/es/components/radio/style/css";
import "element-plus/es/components/radio-button/style/css";
import "element-plus/es/components/radio-group/style/css";
import "element-plus/es/components/result/style/css";
import "element-plus/es/components/row/style/css";
import "element-plus/es/components/scrollbar/style/css";
import "element-plus/es/components/select/style/css";
import "element-plus/es/components/step/style/css";
import "element-plus/es/components/steps/style/css";
import "element-plus/es/components/sub-menu/style/css";
import "element-plus/es/components/switch/style/css";
import "element-plus/es/components/tab-pane/style/css";
import "element-plus/es/components/table/style/css";
import "element-plus/es/components/table-column/style/css";
import "element-plus/es/components/tabs/style/css";
import "element-plus/es/components/tag/style/css";
import "element-plus/es/components/text/style/css";
import "element-plus/es/components/tooltip/style/css";
import "element-plus/es/components/tree/style/css";
import "element-plus/es/components/tree-select/style/css";
import "element-plus/es/components/upload/style/css";
import "element-plus/theme-chalk/dark/css-vars.css";

const ELEMENT_PLUS_COMPONENTS: Array<Plugin & { name?: string }> = [
  ElAlert,
  ElBadge,
  ElBreadcrumb,
  ElBreadcrumbItem,
  ElButton,
  ElButtonGroup,
  ElCard,
  ElCascader,
  ElCheckTag,
  ElCheckbox,
  ElCheckboxGroup,
  ElCol,
  ElCollapse,
  ElCollapseItem,
  ElColorPicker,
  ElConfigProvider,
  ElDatePicker,
  ElDescriptions,
  ElDescriptionsItem,
  ElDialog,
  ElDivider,
  ElDrawer,
  ElDropdown,
  ElDropdownItem,
  ElDropdownMenu,
  ElEmpty,
  ElForm,
  ElFormItem,
  ElIcon,
  ElImage,
  ElInput,
  ElInputNumber,
  ElLink,
  ElMenu,
  ElMenuItem,
  ElOption,
  ElPagination,
  ElPopconfirm,
  ElPopover,
  ElProgress,
  ElRadio,
  ElRadioButton,
  ElRadioGroup,
  ElResult,
  ElRow,
  ElScrollbar,
  ElSelect,
  ElStep,
  ElSteps,
  ElSubMenu,
  ElSwitch,
  ElTabPane,
  ElTable,
  ElTableColumn,
  ElTabs,
  ElTag,
  ElText,
  ElTooltip,
  ElTree,
  ElTreeSelect,
  ElUpload,
];

const ELEMENT_PLUS_PLUGINS: Plugin[] = [
  ElLoading,
  ElMessage,
  ElMessageBox,
  ElNotification,
];

const PRE_AUTH_ICONS: Record<string, Component> = {
  Lock,
  User,
};

let registeredApp: App | null = null;
let iconsLoadPromise: Promise<void> | null = null;

/**
 * 在进入已登录工作区（动态菜单渲染前）按需加载全量 Element Plus 图标，
 * 避免登录首屏提前下载 ~200KB 全量图标集，同时保证数据库任意动态菜单图标名可用。
 */
export const ensureElementPlusIconsRegistered = (): Promise<void> => {
  if (!registeredApp) {
    return Promise.resolve();
  }
  if (!iconsLoadPromise) {
    const app = registeredApp;
    iconsLoadPromise = import("@element-plus/icons-vue")
      .then((icons) => {
        for (const [key, component] of Object.entries(icons)) {
          if (!app.component(key)) {
            app.component(key, component as Component);
          }
        }
      })
      .catch((error) => {
        iconsLoadPromise = null;
        throw error;
      });
  }
  return iconsLoadPromise;
};

export const setupElementPlus: Plugin = {
  install(app: App) {
    registeredApp = app;

    for (const component of ELEMENT_PLUS_COMPONENTS) {
      app.use(component);
    }
    for (const plugin of ELEMENT_PLUS_PLUGINS) {
      app.use(plugin);
    }
    for (const [key, icon] of Object.entries(PRE_AUTH_ICONS)) {
      app.component(key, icon);
    }
  },
};
