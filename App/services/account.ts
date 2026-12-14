import { request } from "@/.cool";

export function validatePasswordChange(
	oldPassword: string,
	newPassword: string,
	confirmPassword: string
): string {
	const current = oldPassword.trim();
	const next = newPassword.trim();
	const confirm = confirmPassword.trim();
	if (current == "") return "请输入原密码";
	if (next.length < 6) return "新密码至少需要6位";
	if (next == current) return "新密码不能与原密码相同";
	if (confirm == "") return "请再次输入新密码";
	if (next != confirm) return "两次输入的新密码不一致";
	return "";
}

export async function changeAccountPassword(
	oldPassword: string,
	newPassword: string
): Promise<void> {
	await request({
		url: "/account/password",
		method: "POST",
		data: {
			old_password: oldPassword.trim(),
			password: newPassword.trim()
		}
	});
}
