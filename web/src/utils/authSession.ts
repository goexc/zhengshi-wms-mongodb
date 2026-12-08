import { ElMessage } from "element-plus";
import { useUserStore } from "@/store/modules/user.ts";
import { useAuthStore } from "@/store/modules/auth.ts";

type RedirectHandler = () => Promise<void> | void;
type RouteResetHandler = () => void;

let redirectHandler: RedirectHandler | null = null;
let routeResetHandler: RouteResetHandler | null = null;
let handlingUnauthorized = false;

export function registerSessionHandlers(handlers: {
  resetRoutes: RouteResetHandler;
  redirectToLogin: RedirectHandler;
}) {
  routeResetHandler = handlers.resetRoutes;
  redirectHandler = handlers.redirectToLogin;
}

export function clearLocalSession() {
  try {
    routeResetHandler?.();
  } catch {
    // Ignore router teardown errors during reset
  }
  const authStore = useAuthStore();
  authStore.clearAuth();
  const userStore = useUserStore();
  userStore.clearSession();
}

export function handleSessionExpired(message = "登录已失效，请重新登录") {
  if (handlingUnauthorized) {
    return;
  }
  handlingUnauthorized = true;
  clearLocalSession();
  ElMessage.error(message);

  Promise.resolve(redirectHandler?.())
    .catch(() => {})
    .finally(() => {
      setTimeout(() => {
        handlingUnauthorized = false;
      }, 800);
    });
}
