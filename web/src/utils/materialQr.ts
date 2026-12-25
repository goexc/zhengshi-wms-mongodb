/**
 * 匹配中文字符（含扩展汉字、康熙/偏旁部首、注音等）及常见中文/全角标点符号（如【】、。，；：！？（）《》「」『』“”‘’——……·等）。
 */
export const CHINESE_OR_PUNCTUATION_RE =
  /[\p{Script=Han}\u2E80-\u2EFF\u2F00-\u2FDF\u2FF0-\u2FFF\u3000-\u303F\u3100-\u312F\u31A0-\u31EF\u3200-\u33FF\uF900-\uFAFF\uFE10-\uFE1F\uFE30-\uFE6F\uFF00-\uFFEF\u00B7\u2014\u2015\u2018\u2019\u201C\u201D\u2026\u2027]/u;

/** 规范化用于生成二维码的物料型号文本（去除首尾空白）。 */
export function normalizeMaterialModelForQr(model?: string | null): string {
  return typeof model === "string" ? model.trim() : "";
}

/**
 * 判断物料型号是否允许生成二维码：
 * - 非空（去首尾空白后）
 * - 不包含任何中文字符或中文标点符号（如【、】、，。等）
 */
export function canGenerateMaterialModelQrCode(model?: string | null): boolean {
  const clean = normalizeMaterialModelForQr(model);
  if (!clean) {
    return false;
  }
  return !CHINESE_OR_PUNCTUATION_RE.test(clean);
}

/** 根据型号生成安全的二维码图片下载文件名。 */
export function buildMaterialQrFilename(model?: string | null): string {
  const clean = normalizeMaterialModelForQr(model);
  const safe = clean
    .replace(/[\\/:*?"<>|\s]+/g, "_")
    .replace(/^_+|_+$/g, "");
  return `material-qr-${safe || "model"}.png`;
}
