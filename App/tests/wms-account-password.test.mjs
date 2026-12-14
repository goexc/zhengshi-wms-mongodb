import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { stripTypeScriptTypes } from "node:module";
import { test } from "node:test";

const source = readFileSync(new URL("../services/account.ts", import.meta.url), "utf8");
const compiled = stripTypeScriptTypes(
	source
		.replace(/^import\s+[\s\S]*?from\s+["'][^"']+["'];?\r?\n/gm, "")
		.replace(/^export\s+/gm, ""),
	{ mode: "strip" }
);

function loadAccountModule(requestImpl) {
	return new Function(
		"request",
		`${compiled}\nreturn { validatePasswordChange, changeAccountPassword };`
	)(requestImpl);
}

test("validatePasswordChange enforces old password, length, non-reuse and confirmation", () => {
	const mod = loadAccountModule(async () => null);
	assert.equal(mod.validatePasswordChange("   ", "new12345", "new12345"), "请输入原密码");
	assert.equal(mod.validatePasswordChange("old123", "12345", "12345"), "新密码至少需要6位");
	assert.equal(mod.validatePasswordChange("same123", "same123", "same123"), "新密码不能与原密码相同");
	assert.equal(mod.validatePasswordChange("old123", "new12345", ""), "请再次输入新密码");
	assert.equal(mod.validatePasswordChange("old123", "new12345", "other123"), "两次输入的新密码不一致");
	assert.equal(mod.validatePasswordChange("old123", "new12345", "new12345"), "");
});

test("changeAccountPassword posts trimmed old_password and password to /account/password", async () => {
	const calls = [];
	const mod = loadAccountModule(async (opts) => {
		calls.push(opts);
		return null;
	});
	await mod.changeAccountPassword(" old123 ", " new12345 ");
	assert.deepEqual(calls, [
		{
			url: "/account/password",
			method: "POST",
			data: {
				old_password: "old123",
				password: "new12345",
			},
		},
	]);
});
