import axios, { AxiosResponse } from "axios";
import { ElMessage } from "element-plus";
import { useUserStore } from "@/store/modules/user.ts";
import { handleSessionExpired } from "@/utils/authSession.ts";

//创建axios实例
const request = axios.create({
  baseURL: import.meta.env.VITE_SERVER,
  timeout: 20000,
});

//请求拦截器
request.interceptors.request.use((config) => {
  const userStore = useUserStore();
  if (userStore.token) {
    config.headers.Authorization = userStore.token;
  }
  return config;
});

//响应拦截器
request.interceptors.response.use(
  async (response: AxiosResponse) => {
    const payload = response.data;
    // Blob 响应若返回 JSON 401（例如导出接口），解包检测并触发登出
    if (
      typeof Blob !== "undefined" &&
      payload instanceof Blob &&
      payload.type.includes("application/json")
    ) {
      try {
        const parsed = JSON.parse(await payload.text());
        if (parsed && typeof parsed === "object" && parsed.code === 401) {
          const msg =
            typeof parsed.msg === "string" && parsed.msg.trim()
              ? parsed.msg
              : "登录已失效，请重新登录";
          handleSessionExpired(msg);
          return Promise.reject(new axios.CanceledError("SESSION_EXPIRED"));
        }
      } catch {
        // Ignore non-JSON blob payload
      }
    }
    // 后端在令牌吊销/账号禁用/版本失效时返回 HTTP 200 + { code: 401 }
    if (payload && typeof payload === "object" && payload.code === 401) {
      const msg =
        typeof payload.msg === "string" && payload.msg.trim()
          ? payload.msg
          : "登录已失效，请重新登录";
      handleSessionExpired(msg);
      return Promise.reject(new axios.CanceledError("SESSION_EXPIRED"));
    }
    return payload;
  },
  (error) => {
    if (axios.isCancel(error)) {
      return Promise.reject(error);
    }

    const status = error.response?.status;
    if (status === 401) {
      handleSessionExpired("登录已过期，请重新登录");
      return Promise.reject(error);
    }

    let msg: string;
    switch (status) {
      case 400: {
        const data = error.response?.data;
        if (typeof data === "string" && data.trim()) {
          msg = data;
        } else if (data && typeof data.msg === "string" && data.msg.trim()) {
          msg = data.msg;
        } else {
          msg = "请求参数错误";
        }
        break;
      }
      case 403:
        msg = "无权访问";
        break;
      case 404:
        msg = "请求地址错误";
        break;
      case 409: {
        const responseMessage = error.response?.data?.msg;
        msg =
          typeof responseMessage === "string" && responseMessage.trim()
            ? responseMessage
            : "数据已变化，请刷新后重试";
        break;
      }
      case 500:
        msg = "服务器出现问题";
        break;
      case 502:
      case 504:
        msg = "网关超时或服务重启中，请核对操作结果";
        break;
      case 503:
        msg = "服务暂时不可用，请核对操作结果";
        break;
      default:
        if (error.code === "ECONNABORTED" || /timeout/i.test(String(error.message ?? ""))) {
          msg = "请求超时，请核对操作结果后重试";
        } else {
          msg = "无网络";
        }
    }
    ElMessage({
      type: "error",
      message: msg,
    });
    return Promise.reject(error);
  },
);
export default request;
