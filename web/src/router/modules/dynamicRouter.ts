import { RouteRecordRaw } from "vue-router";
import { ElNotification } from "element-plus";
import { ensureElementPlusIconsRegistered } from "@/plugins/element-plus";
import { useAuthStore } from "@/store/modules/auth.ts";
import { clearLocalSession } from "@/utils/authSession.ts";
import router from "@/router";

// 引入 views 文件夹下所有 vue 文件
const modules = import.meta.glob("@/views/**/*.vue");
const dynamicRouteRemovers: Array<() => void> = [];

export const clearRegisteredDynamicRoutes = () => {
  while (dynamicRouteRemovers.length > 0) {
    const remove = dynamicRouteRemovers.pop();
    try {
      remove?.();
    } catch {
      // Ignore already-removed routes
    }
  }
};

/**
 * @description 初始化动态路由
 * @returns 是否初始化成功（失败时由路由守卫重定向登录页）
 */
export const initDynamicRouter = async (): Promise<boolean> => {
  const authStore = useAuthStore();

  try {
    // 1.并发获取菜单权限与按需注册全量 Element Plus 图标（不阻塞登录首屏）
    await Promise.all([
      authStore.getAuthMenuList(),
      ensureElementPlusIconsRegistered(),
    ]);

    // 2.判断当前用户有没有菜单权限
    if (!authStore.authMenuListGet.length) {
      ElNotification({
        title: "无权限访问",
        message: "当前账号无任何菜单权限，请联系系统管理员！",
        type: "warning",
        duration: 3000,
      });
      clearLocalSession();
      return false;
    }

    // 3.先清理旧动态路由，再按菜单重新挂载
    clearRegisteredDynamicRoutes();
    authStore.flatMenuListGet.forEach((rawItem) => {
      const item: any = { ...rawItem };
      if (item.children) {
        delete item.children;
      }
      if (item.component && typeof item.component === "string") {
        const loader = modules["/src/views" + item.component + ".vue"];
        if (!loader) {
          console.warn("[dynamicRouter] 未找到视图组件:", item.component);
          return;
        }
        item.component = loader;
      } else if (!item.redirect) {
        // 纯目录节点无需作为无组件页面路由注册
        return;
      }
      const remove = item.meta?.is_full
        ? router.addRoute(item as unknown as RouteRecordRaw)
        : router.addRoute("layout", item as unknown as RouteRecordRaw);
      dynamicRouteRemovers.push(remove);
    });
    return true;
  } catch {
    // 当按钮 || 菜单请求出错时，清空完整会话并交由守卫跳回登录页
    clearLocalSession();
    return false;
  }
};
