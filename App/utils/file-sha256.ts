// #ifdef APP-ANDROID
import File from "java.io.File";
import FileInputStream from "java.io.FileInputStream";
import MessageDigest from "java.security.MessageDigest";
import StringBuilder from "java.lang.StringBuilder";
import Integer from "java.lang.Integer";
import Long from "kotlin.Long";
// #endif

export type LocalFileDigestResult = {
	ok: boolean;
	digest: string;
	size: number;
	reason: string;
};

// #ifdef APP-ANDROID
function resolveAndroidFilePath(filePath: string): string {
	const raw = filePath.trim();
	if (raw == "") return "";
	const converted = UTSAndroid.convert2AbsFullPath(raw).trim();
	if (converted.startsWith("file://")) {
		return converted.substring(7);
	}
	return converted;
}

function computeFileSha256Sync(filePath: string): LocalFileDigestResult {
	const absPath = resolveAndroidFilePath(filePath);
	if (absPath == "") {
		return { ok: false, digest: "", size: 0, reason: "文件路径为空" };
	}
	const file = new File(absPath);
	if (!file.exists() || !file.isFile()) {
		return { ok: false, digest: "", size: 0, reason: "安装包文件不存在" };
	}

	let stream: FileInputStream | null = null;
	try {
		const md = MessageDigest.getInstance("SHA-256");
		stream = new FileInputStream(file);
		const buffer = new ByteArray(65536);
		let totalRead: Long = (0).toLong();
		let readCount: Int = stream.read(buffer);
		while (readCount != -1) {
			if (readCount > 0) {
				md.update(buffer, 0, readCount);
				totalRead += readCount.toLong();
			}
			readCount = stream.read(buffer);
		}

		const fileSize: Long = file.length();
		if (fileSize > (0).toLong() && totalRead != fileSize) {
			return { ok: false, digest: "", size: totalRead, reason: "安装包读取不完整" };
		}

		const digestBytes = md.digest();
		const hex = new StringBuilder();
		for (let i: Int = 0; i < digestBytes.size; i++) {
			const part = Integer.toHexString(0xff & digestBytes[i].toInt());
			if (part.length == 1) {
				hex.append("0");
			}
			hex.append(part);
		}

		return {
			ok: true,
			digest: hex.toString(),
			size: totalRead,
			reason: ""
		};
	} catch (err) {
		console.error("[update] computeLocalFileSha256 failed:", err);
		return { ok: false, digest: "", size: 0, reason: "读取安装包摘要失败" };
	} finally {
		if (stream != null) {
			try {
				stream.close();
			} catch (_) {
				// Ignore stream close errors
			}
		}
	}
}
// #endif

/**
 * 计算本地 APK 文件的 SHA-256 摘要与精确字节大小。
 *
 * 说明：uni-app x Android 端内置的 `FileSystemManager.getFileInfo` 仅支持 `md5` / `sha1`，
 * 传入 `sha256` 会直接进入 fail（errCode=1300022），因此在 Android 端通过原生
 * `java.security.MessageDigest("SHA-256")` 在 IO 线程流式计算并回到主线程返回。
 */
export function computeLocalFileSha256(filePath: string): Promise<LocalFileDigestResult> {
	// #ifdef APP-ANDROID
	return new Promise<LocalFileDigestResult>((resolve) => {
		if (filePath.trim() == "") {
			resolve({ ok: false, digest: "", size: 0, reason: "文件路径为空" });
			return;
		}
		try {
			const mainDispatcher = UTSAndroid.getDispatcher("main");
			const ioDispatcher = UTSAndroid.getDispatcher("io");
			ioDispatcher.async((_: any | null) => {
				const result = computeFileSha256Sync(filePath);
				mainDispatcher.async((_: any | null) => {
					resolve(result);
				}, null);
			}, null);
		} catch (err) {
			console.error("[update] dispatch computeLocalFileSha256 failed:", err);
			resolve({ ok: false, digest: "", size: 0, reason: "启动本地校验线程失败" });
		}
	});
	// #endif
	// #ifndef APP-ANDROID
	return Promise.resolve({ ok: false, digest: "", size: 0, reason: "当前平台不支持本地 APK 校验" });
	// #endif
}
