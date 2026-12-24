// 系统设置（日间案台 / 护眼夜间双模式）
import { defineStore } from "pinia";
import piniaPersistConfig from "@/config/piniaPersist";

const applyThemeClass = (theme: string) => {
  if (typeof document === "undefined") return;
  const html = document.documentElement;
  html.classList.toggle("dark", theme === "dark");
  // 移除历史自由调色盘残留的行内覆盖，保持全站账簿靛蓝主色统一
  html.style.removeProperty("--el-color-primary");
};

const useSettingStore = defineStore("Setting", {
  state: () => {
    return {
      theme: "", // 默认为空（日间案台），"dark" 为护眼夜间模式
      color: "", // 保留持久化字段兼容旧存储与单测，不再覆盖全局品牌主色
    };
  },
  actions: {
    // 切换日间 / 护眼夜间模式
    changeTheme(night: boolean) {
      this.theme = night ? "dark" : "";
      applyThemeClass(this.theme);
    },
    // 保留旧方法签名兼容外部调用
    changeColor(color: string) {
      this.color = color;
    },
    // 启动初始化主题
    initSetting() {
      applyThemeClass(this.theme);
    },
  },
  getters: {
    isDark: (state) => state.theme === "dark",
  },
  persist: piniaPersistConfig("p_setting"),
});

export default useSettingStore;
