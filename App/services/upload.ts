import { config } from "@/config";
import { parseToObject } from "@/.cool";
import { user } from "@/.cool/store/user";

function parseUploadBody(raw: string): UTSJSONObject | null {
	try {
		const parsed = JSON.parse(raw);
		if (parsed != null && typeof parsed == "object" && !Array.isArray(parsed)) {
			return parsed as UTSJSONObject;
		}
	} catch (_) {
		return null;
	}
	return null;
}

export function uploadScopedImage(filePath: string, scope: string): Promise<string> {
	if (!user.hasCredential()) {
		user.logout();
		return new Promise<string>((_resolve, reject) => {
			reject(new Error("登录已过期，请重新登录"));
		});
	}
	const credential = user.token ?? "";
	const revision = user.revision.value;
	return new Promise<string>((resolve, reject) => {
		uni.uploadFile({
			url: config.baseUrl + "/images",
			filePath,
			name: "files",
			formData: { scope },
			header: { Authorization: credential },
			timeout: 60000,
			success(res) {
				if (credential != user.token || revision != user.revision.value) {
					reject(new Error("会话已变更，请重新操作"));
					return;
				}
				const status = res.statusCode;
				const body = parseUploadBody(res.data);
				const rawCode = body == null ? null : body["code"];
				const code = typeof rawCode == "number" && Number.isFinite(rawCode as number) ? (rawCode as number) : 0;
				const rawMsg = body == null ? null : body["msg"];
				const msg = typeof rawMsg == "string" ? (rawMsg as string).trim() : "";
				if (status == 401 || code == 401) {
					user.logout();
					reject(new Error(msg != "" ? msg : "登录已过期，请重新登录"));
					return;
				}
				if (status >= 200 && status < 300 && code == 200 && body != null) {
					const data = parseToObject(body["data"]);
					const url = data["url"];
					if (typeof url == "string" && (url as string).trim() != "") {
						resolve((url as string).trim());
						return;
					}
					reject(new Error("上传响应缺少图片地址"));
					return;
				}
				if (status == 403 || code == 403) {
					reject(new Error(msg != "" ? msg : "没有该业务附件上传权限"));
					return;
				}
				reject(new Error(msg != "" ? msg : "图片上传失败，请重试"));
			},
			fail(err) {
				reject(new Error(err.errMsg != "" ? err.errMsg : "网络异常，图片上传失败"));
			}
		});
	});
}

export function uploadOutboundReceiptImage(filePath: string): Promise<string> {
	return uploadScopedImage(filePath, "outbound_receipt");
}
