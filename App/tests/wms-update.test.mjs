import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const read = relative => readFileSync(new URL(`../${relative}`, import.meta.url), 'utf8');
const stripImports = source =>
  source
    .replace(/^import\s+[\s\S]*?from\s+["'][^"']+["'];?\r?\n/gm, '')
    .replace(/^export\s+/gm, '');
const compile = source => stripTypeScriptTypes(stripImports(source), { mode: 'strip' });
const plain = value => JSON.parse(JSON.stringify(value ?? {}));

function buildAppVersionModule(platform = 'android', baseInfo = { appVersion: '2.0.3', appVersionCode: '203' }) {
  const source = read('utils/app-version.ts');
  // Emulate #ifdef APP-ANDROID vs #ifndef APP-ANDROID branch selection
  const branch = platform === 'android'
    ? source.replace(/\/\/ #ifndef APP-ANDROID[\s\S]*?\/\/ #endif/g, '')
    : source.replace(/\/\/ #ifdef APP-ANDROID[\s\S]*?\/\/ #endif/g, '');
  const uni = {
    getAppBaseInfo: () => baseInfo,
  };
  return new Function(
    'config', 'fallbackVersionCode', 'uni',
    `${compile(branch)}\nreturn { parseVersionCode, getLocalAppVersion, formatAppVersionLabel, formatUpdateBytes, splitReleaseNotes, resolveUpdateDownloadUrl };`
  )({ version: '2.0.3' }, 203, uni);
}

function buildUpdateHarness({ platform = 'android', versionCode = 203, versionName = '2.0.3', now = 1_800_000_000_000 } = {}) {
  const storage = new Map();
  const requests = [];
  const downloads = [];
  const installed = [];
  const unlinked = [];
  const toasts = [];
  const openedWeb = [];
  const dialogs = [];
  let currentNow = now;
  let fileInfoHandler = () => ({ digest: '', size: 0 });
  let installResult = { ok: true, errMsg: '' };
  let canInstallPackages = true;
  let openedInstallSettings = 0;

  const appVer = buildAppVersionModule(platform, { appVersion: versionName, appVersionCode: String(versionCode) });
  const source = read('services/update.ts')
    .replace(/\/\/ #ifndef APP-ANDROID[\s\S]*?\/\/ #endif/g, '');

  const uni = {
    env: {
      CACHE_PATH: '/sandbox/cache',
    },
    getStorageSync: key => storage.get(key) ?? '',
    setStorageSync: (key, value) => storage.set(key, value),
    removeStorageSync: key => storage.delete(key),
    showToast: opts => toasts.push(opts.title),
    request: opts => requests.push(opts),
    openDialogPage: opts => {
      const page = { route: opts.url };
      dialogs.push({ action: 'open', url: opts.url });
      opts.success?.(page);
      return page;
    },
    closeDialogPage: () => {
      dialogs.push({ action: 'close' });
    },
    getFileSystemManager: () => ({
      unlink: opts => {
        unlinked.push(opts.filePath);
        opts.success?.();
      },
      unlinkSync: filePath => {
        unlinked.push(filePath);
      },
    }),
    downloadFile: opts => {
      let progressCb = null;
      const entry = {
        opts,
        aborted: false,
        emitProgress: evt => progressCb?.(evt),
        succeed: (tempFilePath, statusCode = 200) => opts.success?.({ tempFilePath, statusCode }),
        fail: () => opts.fail?.({ errMsg: 'download failed' }),
      };
      downloads.push(entry);
      return {
        onProgressUpdate: cb => { progressCb = cb; },
        abort: () => { entry.aborted = true; },
      };
    },
    installApk: opts => {
      installed.push(opts.filePath);
      if (installResult.ok) opts.success?.({});
      else opts.fail?.({ errMsg: installResult.errMsg || 'permission denied' });
    },
  };

  const computeLocalFileSha256 = async filePath => {
    const res = fileInfoHandler(filePath, 'sha256');
    if (res && !res.fail) {
      return { ok: true, digest: res.digest ?? '', size: res.size ?? 0, reason: '' };
    }
    return { ok: false, digest: '', size: 0, reason: res?.reason || '读取安装包摘要失败' };
  };

  class FixedDate extends Date {
    static now() { return currentNow; }
  }

  const mod = new Function(
    'reactive', 'parseToObject', 'appId', 'config', 'getLocalAppVersion', 'resolveUpdateDownloadUrl', 'computeLocalFileSha256', 'canRequestPackageInstalls', 'openUnknownSourcesSettings', 'openWeb', 'uni', 'Date',
    `${compile(source)}
     return {
       updateState, normalizeAppUpdateInfo, shouldSuppressOptionalPrompt, cleanupStaleCachedApk,
       restorePersistedForceUpdate, openInstallPermissionSettings, handleInstallPermissionReturn,
       isValidSha256, isDigestAndSizeValid, checkForAppUpdate, openUpdateDialog, closeUpdateDialog,
       markUpdateDialogClosed, ensureForceUpdateGuard,
       dismissOptionalUpdate, cancelApkDownload, openBrowserDownloadFallback, startApkDownloadAndInstall,
       STORAGE_KEY_DISMISSED, STORAGE_KEY_CACHED_APK, STORAGE_KEY_FORCE_GATE, UPDATE_CHECK_THROTTLE_MS,
       UPDATE_CHECK_FAILURE_BACKOFF_MS, UPDATE_DISMISS_COOLDOWN_MS
     };`
  )(
    obj => obj,
    plain,
    '__UNI__F188260',
    { baseUrl: 'https://wmsx.api.goexc.cn:1443', version: versionName },
    appVer.getLocalAppVersion,
    appVer.resolveUpdateDownloadUrl,
    computeLocalFileSha256,
    () => canInstallPackages,
    () => { openedInstallSettings += 1; return true; },
    url => { openedWeb.push(url); return true; },
    uni,
    FixedDate
  );

  return {
    mod, storage, requests, downloads, installed, unlinked, toasts, openedWeb, dialogs,
    advance: ms => { currentNow += ms; },
    setFileInfo: fn => { fileInfoHandler = fn; },
    setInstallResult: res => { installResult = res; },
    setCanInstallPackages: value => { canInstallPackages = value; },
    getOpenedInstallSettings: () => openedInstallSettings,
  };
}

test('manifest.json is the single source of truth injected into App/config/index.ts at build time', () => {
  const manifestPath = fileURLToPath(new URL('../manifest.json', import.meta.url));
  const manifest = JSON.parse(read('manifest.json'));
  const configSource = read('config/index.ts');
  assert.match(configSource, /export\s+const\s+appId\s*=\s*"__MANIFEST_APP_ID__";/);
  assert.match(configSource, /export\s+const\s+fallbackVersionCode\s*=\s*0;/);
  assert.match(configSource, /name:\s*"__MANIFEST_APP_NAME__"/);
  assert.match(configSource, /version:\s*"__MANIFEST_VERSION_NAME__"/);
  assert.match(configSource, /"\/app\/version\/check"/);

  const viteSource = read('vite.config.ts')
    .replace(/^export\s+default[\s\S]*$/m, '')
    .replace(/^for\s*\(const i in proxy\)[\s\S]*?\}\r?\n/m, '');
  const helpers = new Function(
    'existsSync', 'readFileSync', 'dirname', 'join', 'resolvePath', 'defineConfig', 'cool', 'proxy', 'tailwindcss', 'uni',
    `${compile(viteSource)}\nreturn { readManifestMeta, injectManifestMeta };`
  )(existsSync, readFileSync, () => '', (...parts) => parts.join('/'), (...parts) => parts.join('/'), () => {}, () => {}, {}, () => {}, () => {});

  const meta = helpers.readManifestMeta(manifestPath);
  assert.deepEqual(meta, {
    appId: manifest.appid,
    name: manifest.name,
    versionName: manifest.versionName,
    versionCode: parseInt(`${manifest.versionCode}`, 10),
  });

  const injected = helpers.injectManifestMeta(configSource, meta);
  assert.match(injected, new RegExp(`export\\s+const\\s+appId\\s*=\\s*"${manifest.appid}";`));
  assert.match(injected, new RegExp(`export\\s+const\\s+fallbackVersionCode\\s*=\\s*${meta.versionCode};`));
  assert.match(injected, new RegExp(`name:\\s*"${manifest.name}"`));
  assert.match(injected, new RegExp(`version:\\s*"${manifest.versionName.replaceAll('.', '\\.')}"`));

  // Bumping manifest metadata automatically updates transformed config without editing config/index.ts.
  const bumped = helpers.injectManifestMeta(configSource, {
    appId: '__UNI__NEXT',
    name: '双喜新版本',
    versionName: '2.9.1',
    versionCode: 291,
  });
  assert.match(bumped, /export\s+const\s+fallbackVersionCode\s*=\s*291;/);
  assert.match(bumped, /version:\s*"2\.9\.1"/);
});

test('resolveUpdateDownloadUrl enforces same-origin HTTPS and backend download path', () => {
  const util = buildAppVersionModule('android');
  const base = 'https://wmsx.api.goexc.cn:1443';
  assert.equal(
    util.resolveUpdateDownloadUrl('/app/version/download?id=abc&v=204', base),
    'https://wmsx.api.goexc.cn:1443/app/version/download?id=abc&v=204'
  );
  assert.equal(
    util.resolveUpdateDownloadUrl('https://wmsx.api.goexc.cn:1443/app/version/download?id=abc&v=204', base),
    'https://wmsx.api.goexc.cn:1443/app/version/download?id=abc&v=204'
  );
  // Reject foreign domain, HTTP downgrade, or non-download path
  assert.equal(util.resolveUpdateDownloadUrl('https://evil.example.com/app/version/download?id=1', base), '');
  assert.equal(util.resolveUpdateDownloadUrl('http://wmsx.api.goexc.cn:1443/app/version/download?id=1', base), '');
  assert.equal(util.resolveUpdateDownloadUrl('https://wmsx.api.goexc.cn:1443/other/file.apk', base), '');
});

test('optional update can be dismissed for 24h on auto-check but manual check still opens dialog', async () => {
  const h = buildUpdateHarness({ versionCode: 203 });
  const validSha = 'a'.repeat(64);
  const checkPayload = {
    code: 200,
    msg: '成功',
    data: {
      has_update: true,
      update_mode: 'optional',
      latest_version_name: '2.0.4',
      latest_version_code: 204,
      min_supported_version_code: 200,
      title: '发现新版本 v2.0.4',
      release_notes: '优化性能',
      download_url: '/app/version/download?id=507f1f77bcf86cd799439011&v=204',
      file_size: 1024,
      sha256: validSha,
      published_at: 1765152000,
    },
  };

  const p1 = h.mod.checkForAppUpdate(false);
  assert.equal(h.requests.length, 1);
  assert.equal(h.requests[0].url, 'https://wmsx.api.goexc.cn:1443/app/version/check');
  assert.equal(h.requests[0].data.version_code, 203);
  h.requests[0].success({ statusCode: 200, data: checkPayload });
  await p1;

  assert.equal(h.mod.updateState.hasUpdate, true);
  assert.equal(h.mod.updateState.isForce, false);
  assert.equal(h.dialogs.filter(d => d.action === 'open').length, 1);

  // Dismiss optional update
  h.mod.dismissOptionalUpdate();
  assert.equal(h.mod.updateState.dialogOpen, false);

  // Advance past 30-min check throttle but still inside 24h dismiss cooldown
  h.advance(h.mod.UPDATE_CHECK_THROTTLE_MS + 1000);
  const p2 = h.mod.checkForAppUpdate(false);
  h.requests[1].success({ statusCode: 200, data: checkPayload });
  await p2;
  assert.equal(h.dialogs.filter(d => d.action === 'open').length, 1);

  // Manual check ignores 24h dismiss cooldown and opens dialog
  const p3 = h.mod.checkForAppUpdate(true);
  h.requests[2].success({ statusCode: 200, data: checkPayload });
  await p3;
  assert.equal(h.dialogs.filter(d => d.action === 'open').length, 2);
});

test('download verifies SHA-256 strictly, removes tampered file, and installs verified APK', async () => {
  const h = buildUpdateHarness({ versionCode: 203 });
  const expectedSha = 'b'.repeat(64);
  const p = h.mod.checkForAppUpdate(true);
  h.requests[0].success({
    statusCode: 200,
    data: {
      code: 200,
      msg: '成功',
      data: {
        has_update: true,
        update_mode: 'force',
        latest_version_name: '2.0.4',
        latest_version_code: 204,
        title: '强制更新',
        release_notes: '安全修复',
        download_url: '/app/version/download?id=507f1f77bcf86cd799439011&v=204',
        file_size: 2048,
        sha256: expectedSha,
      },
    },
  });
  await p;
  assert.equal(h.mod.updateState.isForce, true);

  // Attempt 1: SHA-256 mismatch -> must unlink file and block installApk
  h.setFileInfo(() => ({ digest: 'c'.repeat(64), size: 2048 }));
  const badRun = h.mod.startApkDownloadAndInstall();
  assert.equal(h.downloads[0].opts.filePath, '/sandbox/cache/wms-update-v204.apk');
  h.downloads[0].emitProgress({ progress: 50, totalBytesWritten: 1024, totalBytesExpectedToWrite: 2048 });
  assert.equal(h.mod.updateState.progress, 50);
  h.downloads[0].succeed('/cache/bad.apk');
  await badRun;
  assert.equal(h.mod.updateState.stage, 'failed');
  assert.ok(h.unlinked.includes('/cache/bad.apk'));
  assert.deepEqual(h.installed, []);

  // Attempt 2: SHA-256 & size match -> installs and caches path
  h.setFileInfo(() => ({ digest: expectedSha.toUpperCase(), size: 2048 }));
  const goodRun = h.mod.startApkDownloadAndInstall();
  h.downloads[1].succeed('/cache/good-204.apk');
  await goodRun;
  assert.deepEqual(h.installed, ['/cache/good-204.apk']);
  assert.equal(h.mod.updateState.stage, 'prompt');

  // Attempt 3: Clicking update again reuses verified local APK cache without downloading again
  const reuseRun = h.mod.startApkDownloadAndInstall();
  await reuseRun;
  assert.equal(h.downloads.length, 2);
  assert.deepEqual(h.installed, ['/cache/good-204.apk', '/cache/good-204.apk']);

  // Browser fallback opens validated download URL
  h.mod.openBrowserDownloadFallback();
  assert.deepEqual(h.openedWeb, ['https://wmsx.api.goexc.cn:1443/app/version/download?id=507f1f77bcf86cd799439011&v=204']);
});

test('cleanupStaleCachedApk removes old downloaded APK after upgrading to newer version', () => {
  const h = buildUpdateHarness({ versionCode: 204, versionName: '2.0.4' });
  h.storage.set(
    h.mod.STORAGE_KEY_CACHED_APK,
    JSON.stringify({ version_code: 204, sha256: 'd'.repeat(64), file_path: '/cache/old-204.apk', file_size: 100 })
  );
  h.mod.cleanupStaleCachedApk();
  assert.deepEqual(h.unlinked, ['/cache/old-204.apk']);
  assert.equal(h.storage.has(h.mod.STORAGE_KEY_CACHED_APK), false);
});

test('offline cold-start failure uses short backoff instead of locking auto-check for 30 minutes', async () => {
  const h = buildUpdateHarness({ versionCode: 203 });
  const p1 = h.mod.checkForAppUpdate(false);
  assert.equal(h.requests.length, 1);
  h.requests[0].fail();
  await p1;

  // Immediate retry within failure backoff is throttled
  await h.mod.checkForAppUpdate(false);
  assert.equal(h.requests.length, 1);

  // After short failure backoff (30s, far shorter than 30 min), auto-check retries cleanly
  h.advance(h.mod.UPDATE_CHECK_FAILURE_BACKOFF_MS + 1000);
  const p2 = h.mod.checkForAppUpdate(false);
  assert.equal(h.requests.length, 2);
  h.requests[1].success({
    statusCode: 200,
    data: {
      code: 200,
      msg: '成功',
      data: {
        has_update: true,
        update_mode: 'force',
        latest_version_name: '2.0.4',
        latest_version_code: 204,
        title: '强制更新',
        release_notes: '安全修复',
        download_url: '/app/version/download?id=507f1f77bcf86cd799439011&v=204',
        file_size: 2048,
        sha256: 'e'.repeat(64),
      },
    },
  });
  await p2;
  assert.equal(h.mod.updateState.isForce, true);
  assert.equal(h.dialogs.filter(d => d.action === 'open').length, 1);
});

test('force update dialog automatically re-opens when host page unmount closes it', async () => {
  const h = buildUpdateHarness({ versionCode: 203 });
  const p = h.mod.checkForAppUpdate(false);
  h.requests[0].success({
    statusCode: 200,
    data: {
      code: 200,
      msg: '成功',
      data: {
        has_update: true,
        update_mode: 'force',
        latest_version_name: '2.0.4',
        latest_version_code: 204,
        title: '强制更新',
        release_notes: '必须升级',
        download_url: '/app/version/download?id=507f1f77bcf86cd799439011&v=204',
        file_size: 2048,
        sha256: 'f'.repeat(64),
      },
    },
  });
  await p;
  assert.equal(h.dialogs.filter(d => d.action === 'open').length, 1);

  // Simulate host page redirect / unload closing the dialogPage
  h.mod.markUpdateDialogClosed();
  assert.equal(h.mod.updateState.dialogOpen, false);

  // Wait past the 180ms re-attach guard timer
  await new Promise(resolve => setTimeout(resolve, 260));
  assert.equal(h.mod.updateState.dialogOpen, true);
  assert.equal(h.dialogs.filter(d => d.action === 'open').length, 2);
});

test('malformed or missing sha256 cannot trigger force-update lock and superseded cached APK is cleaned up', async () => {
  const h = buildUpdateHarness({ versionCode: 203 });
  const badInfo = h.mod.normalizeAppUpdateInfo(
    {
      has_update: true,
      update_mode: 'force',
      latest_version_name: '2.0.4',
      latest_version_code: 204,
      download_url: '/app/version/download?id=507f1f77bcf86cd799439011&v=204',
      file_size: 2048,
      sha256: 'not-a-valid-sha256',
    },
    'https://wmsx.api.goexc.cn:1443'
  );
  assert.equal(badInfo.has_update, false);
  assert.equal(badInfo.update_mode, 'none');
  assert.equal(badInfo.sha256, '');
  assert.equal(h.mod.isValidSha256('g'.repeat(64)), false);
  assert.equal(h.mod.isValidSha256('A'.repeat(64)), true);

  // Pre-seed cached APK for v204, then upgrade directly to v205 -> must unlink old v204 APK
  h.storage.set(
    h.mod.STORAGE_KEY_CACHED_APK,
    JSON.stringify({ version_code: 204, sha256: 'a'.repeat(64), file_path: '/cache/stale-204.apk', file_size: 1024 })
  );
  const sha205 = '9'.repeat(64);
  const p = h.mod.checkForAppUpdate(true);
  h.requests[0].success({
    statusCode: 200,
    data: {
      code: 200,
      msg: '成功',
      data: {
        has_update: true,
        update_mode: 'optional',
        latest_version_name: '2.0.5',
        latest_version_code: 205,
        title: '发现新版本 v2.0.5',
        release_notes: '修复问题',
        download_url: '/app/version/download?id=507f1f77bcf86cd799439011&v=205',
        file_size: 4096,
        sha256: sha205,
      },
    },
  });
  await p;
  h.setFileInfo(() => ({ digest: sha205, size: 4096 }));
  const dl = h.mod.startApkDownloadAndInstall();
  assert.equal(h.downloads[0].opts.filePath, '/sandbox/cache/wms-update-v205.apk');
  h.downloads[0].succeed('/cache/good-205.apk');
  await dl;
  assert.ok(h.unlinked.includes('/cache/stale-204.apk'));
  assert.deepEqual(h.installed, ['/cache/good-205.apk']);
});

test('Android APK SHA-256 verification does not rely on unsupported FileSystemManager.getFileInfo(sha256)', async () => {
  const updateSource = read('services/update.ts');
  assert.doesNotMatch(updateSource, /getFileInfo\s*\(/);
  assert.doesNotMatch(updateSource, /digestAlgorithm\s*:\s*["']sha256["']/);
  assert.match(updateSource, /computeLocalFileSha256/);

  // Simulate Android native Java classes (File, FileInputStream, MessageDigest, StringBuilder, Integer, ByteArray)
  const fileShaSource = read('utils/file-sha256.ts')
    .replace(/\/\/ #ifndef APP-ANDROID[\s\S]*?\/\/ #endif/g, '')
    .replace(/\b(toInt|toLong)\(\)/g, 'valueOf()');

  const payload = Buffer.concat([
    Buffer.from([0x50, 0x4b, 0x03, 0x04, 0x00, 0x01, 0x0f, 0x80, 0xfe, 0xff]),
    Buffer.from('shuangxi-wms-apk-integrity-payload-2.0.4'.repeat(5000), 'utf8'),
  ]);
  const expectedSha256 = createHash('sha256').update(payload).digest('hex');

  const dispatched = [];
  let streamClosed = false;
  const virtualFiles = new Map([['/storage/emulated/0/Android/data/uni.app.UNIF188260/cache/wms-update-v204.apk', payload]]);

  class FakeByteArray extends Int8Array {
    get size() { return this.length; }
  }
  class FakeFile {
    constructor(p) { this.p = p; }
    exists() { return virtualFiles.has(this.p); }
    isFile() { return virtualFiles.has(this.p); }
    length() { return virtualFiles.get(this.p)?.length ?? 0; }
  }
  class FakeFileInputStream {
    constructor(file) {
      this.buf = virtualFiles.get(file.p);
      this.offset = 0;
    }
    read(target) {
      if (this.offset >= this.buf.length) return -1;
      const chunk = Math.min(target.length, this.buf.length - this.offset);
      for (let i = 0; i < chunk; i++) {
        // Signed 8-bit Java/Kotlin byte semantics (-128..127)
        const v = this.buf[this.offset + i];
        target[i] = v > 127 ? v - 256 : v;
      }
      this.offset += chunk;
      return chunk;
    }
    close() { streamClosed = true; }
  }
  const FakeMessageDigest = {
    getInstance(alg) {
      assert.equal(alg, 'SHA-256');
      const hasher = createHash('sha256');
      return {
        update(bytes, offset, len) {
          const out = Buffer.alloc(len);
          for (let i = 0; i < len; i++) {
            out[i] = bytes[offset + i] & 0xff;
          }
          hasher.update(out);
        },
        digest() {
          const raw = hasher.digest();
          const signed = new FakeByteArray(raw.length);
          for (let i = 0; i < raw.length; i++) {
            signed[i] = raw[i] > 127 ? raw[i] - 256 : raw[i];
          }
          return signed;
        },
      };
    },
  };
  class FakeStringBuilder {
    constructor() { this.parts = []; }
    append(s) { this.parts.push(String(s)); return this; }
    toString() { return this.parts.join(''); }
  }
  const FakeInteger = {
    toHexString(n) { return (n >>> 0).toString(16); },
  };
  const FakeUTSAndroid = {
    convert2AbsFullPath(p) {
      if (p.startsWith('unifile://cache/')) {
        return `/storage/emulated/0/Android/data/uni.app.UNIF188260/cache/${p.slice('unifile://cache/'.length)}`;
      }
      return p;
    },
    getDispatcher(name) {
      return {
        async(fn) {
          dispatched.push(name);
          fn(null);
        },
      };
    },
  };

  const helper = new Function(
    'File', 'FileInputStream', 'MessageDigest', 'StringBuilder', 'Integer', 'ByteArray', 'UTSAndroid',
    `${compile(fileShaSource)}\nreturn { computeLocalFileSha256 };`
  )(FakeFile, FakeFileInputStream, FakeMessageDigest, FakeStringBuilder, FakeInteger, FakeByteArray, FakeUTSAndroid);

  const okRes = await helper.computeLocalFileSha256('unifile://cache/wms-update-v204.apk');
  assert.equal(okRes.ok, true);
  assert.equal(okRes.digest, expectedSha256);
  assert.equal(okRes.size, payload.length);
  assert.equal(streamClosed, true);
  assert.deepEqual(dispatched, ['io', 'main']);

  const missingRes = await helper.computeLocalFileSha256('unifile://cache/nonexistent.apk');
  assert.equal(missingRes.ok, false);
  assert.match(missingRes.reason, /不存在/);
});

test('verification error surfaces concrete failure reason (size mismatch vs digest mismatch)', async () => {
  const h = buildUpdateHarness({ versionCode: 203 });
  const expectedSha = 'a'.repeat(64);
  const p = h.mod.checkForAppUpdate(true);
  h.requests[0].success({
    statusCode: 200,
    data: {
      code: 200,
      msg: '成功',
      data: {
        has_update: true,
        update_mode: 'optional',
        latest_version_name: '2.0.4',
        latest_version_code: 204,
        title: '发现新版本',
        release_notes: '修复校验',
        download_url: '/app/version/download?id=507f1f77bcf86cd799439011&v=204',
        file_size: 4096,
        sha256: expectedSha,
      },
    },
  });
  await p;

  // Size mismatch surfaces actual vs expected bytes
  h.setFileInfo(() => ({ digest: expectedSha, size: 1024 }));
  const sizeRun = h.mod.startApkDownloadAndInstall();
  // Stale target file must be unlinked synchronously before download begins
  assert.ok(h.unlinked.includes('/sandbox/cache/wms-update-v204.apk'));
  h.downloads[0].succeed('/sandbox/cache/wms-update-v204.apk');
  await sizeRun;
  assert.equal(h.mod.updateState.stage, 'failed');
  assert.match(h.mod.updateState.error, /文件大小不一致/);
});

test('cancelling download and retrying immediately prevents stale fail callback from clobbering new APK', async () => {
  const h = buildUpdateHarness({ versionCode: 203 });
  const expectedSha = 'd'.repeat(64);
  const p = h.mod.checkForAppUpdate(true);
  h.requests[0].success({
    statusCode: 200,
    data: {
      code: 200,
      msg: '成功',
      data: {
        has_update: true,
        update_mode: 'optional',
        latest_version_name: '2.0.5',
        latest_version_code: 205,
        title: '发现新版本',
        release_notes: '竞态修复',
        download_url: '/app/version/download?id=507f1f77bcf86cd799439012&v=205',
        file_size: 4096,
        sha256: expectedSha,
      },
    },
  });
  await p;

  h.setFileInfo(() => ({ digest: expectedSha, size: 4096 }));
  const firstRun = h.mod.startApkDownloadAndInstall();
  assert.equal(h.downloads.length, 1);

  // User cancels attempt #1 before its async fail callback arrives, then immediately retries (#2)
  h.mod.cancelApkDownload();
  assert.equal(h.downloads[0].aborted, true);
  assert.equal(h.mod.updateState.stage, 'prompt');

  const secondRun = h.mod.startApkDownloadAndInstall();
  assert.equal(h.downloads.length, 2);
  assert.equal(h.mod.updateState.stage, 'downloading');

  // Stale fail callback from attempt #1 arrives while attempt #2 is actively downloading
  h.downloads[0].fail();
  await firstRun;
  assert.equal(h.mod.updateState.stage, 'downloading');

  // Attempt #2 finishes cleanly and installs without being deleted by stale state
  h.downloads[1].succeed('/sandbox/cache/wms-update-v205.apk');
  await secondRun;
  assert.deepEqual(h.installed, ['/sandbox/cache/wms-update-v205.apk']);
  assert.equal(h.mod.updateState.stage, 'prompt');
});

test('persisted force-update gate blocks offline cold start and clears once upgraded', async () => {
  const h1 = buildUpdateHarness({ versionCode: 203 });
  const expectedSha = 'e'.repeat(64);
  const p1 = h1.mod.checkForAppUpdate(false);
  h1.requests[0].success({
    statusCode: 200,
    data: {
      code: 200,
      msg: '成功',
      data: {
        has_update: true,
        update_mode: 'force',
        latest_version_name: '2.0.6',
        latest_version_code: 206,
        min_supported_version_code: 205,
        title: '必须升级',
        release_notes: '安全修复',
        download_url: '/app/version/download?id=507f1f77bcf86cd799439013&v=206',
        file_size: 4096,
        sha256: expectedSha,
      },
    },
  });
  await p1;
  const savedGate = h1.storage.get(h1.mod.STORAGE_KEY_FORCE_GATE);
  assert.ok(savedGate, 'force update metadata should be persisted');

  // Offline cold start at version 203 restores force gate even if check endpoint fails
  const h2 = buildUpdateHarness({ versionCode: 203 });
  h2.storage.set(h2.mod.STORAGE_KEY_FORCE_GATE, savedGate);
  const p2 = h2.mod.checkForAppUpdate(false);
  h2.requests[0].fail();
  await p2;
  assert.equal(h2.mod.updateState.isForce, true);
  assert.equal(h2.mod.updateState.hasUpdate, true);
  assert.equal(h2.mod.updateState.dialogOpen, true);

  // Upgraded app (version 206) clears persisted force gate cleanly
  const h3 = buildUpdateHarness({ versionCode: 206, versionName: '2.0.6' });
  h3.storage.set(h3.mod.STORAGE_KEY_FORCE_GATE, savedGate);
  assert.equal(h3.mod.restorePersistedForceUpdate(), false);
  assert.equal(h3.storage.has(h3.mod.STORAGE_KEY_FORCE_GATE), false);

  // Corrupted/non-object JSON in force gate storage and null normalize input are safely ignored
  for (const raw of ['null', '[]', '"str"', '123']) {
    const h4 = buildUpdateHarness({ versionCode: 203 });
    h4.storage.set(h4.mod.STORAGE_KEY_FORCE_GATE, raw);
    assert.equal(h4.mod.restorePersistedForceUpdate(), false);
  }
  assert.equal(h3.mod.normalizeAppUpdateInfo(null, 'https://wmsx.api.goexc.cn:1443').has_update, false);
});

test('missing unknown-sources install permission guides user to settings while keeping verified APK cache', async () => {
  const h = buildUpdateHarness({ versionCode: 203 });
  h.setCanInstallPackages(false);
  const expectedSha = 'f'.repeat(64);
  const p = h.mod.checkForAppUpdate(true);
  h.requests[0].success({
    statusCode: 200,
    data: {
      code: 200,
      msg: '成功',
      data: {
        has_update: true,
        update_mode: 'optional',
        latest_version_name: '2.0.7',
        latest_version_code: 207,
        title: '权限测试',
        release_notes: '测试权限引导',
        download_url: '/app/version/download?id=507f1f77bcf86cd799439014&v=207',
        file_size: 2048,
        sha256: expectedSha,
      },
    },
  });
  await p;

  h.setFileInfo(() => ({ digest: expectedSha, size: 2048 }));
  const run1 = h.mod.startApkDownloadAndInstall();
  h.downloads[0].succeed('/sandbox/cache/wms-update-v207.apk');
  await run1;

  assert.equal(h.mod.updateState.stage, 'failed');
  assert.equal(h.mod.updateState.needsInstallPermission, true);
  assert.equal(h.installed.length, 0);
  assert.equal(h.mod.openInstallPermissionSettings(), true);
  assert.equal(h.getOpenedInstallSettings(), 1);

  // After user grants permission, retry reuses verified cached APK without re-downloading
  h.setCanInstallPackages(true);
  await h.mod.startApkDownloadAndInstall();
  assert.equal(h.downloads.length, 1);
  assert.deepEqual(h.installed, ['/sandbox/cache/wms-update-v207.apk']);
  assert.equal(h.mod.updateState.needsInstallPermission, false);
});

test('returning from install permission settings auto-resumes cached APK once and respects ungranted or manual states', async () => {
  const h = buildUpdateHarness({ versionCode: 207, versionName: '2.0.7' });
  h.setCanInstallPackages(false);
  const expectedSha = '1'.repeat(64);
  const p = h.mod.checkForAppUpdate(true);
  h.requests[0].success({
    statusCode: 200,
    data: {
      code: 200,
      msg: '成功',
      data: {
        has_update: true,
        update_mode: 'optional',
        latest_version_name: '2.0.8',
        latest_version_code: 208,
        title: '精简页面元素',
        release_notes: '突出重点元素',
        download_url: '/app/version/download?id=507f1f77bcf86cd799439015&v=208',
        file_size: 4096,
        sha256: expectedSha,
      },
    },
  });
  await p;

  h.setFileInfo(() => ({ digest: expectedSha, size: 4096 }));
  const run1 = h.mod.startApkDownloadAndInstall();
  h.downloads[0].succeed('/sandbox/cache/wms-update-v208.apk');
  await run1;
  assert.equal(h.mod.updateState.stage, 'failed');
  assert.equal(h.mod.updateState.needsInstallPermission, true);
  assert.match(h.mod.updateState.error, /继续安装/);

  // Returning without granting permission keeps error & button visible
  assert.equal(h.mod.openInstallPermissionSettings(), true);
  assert.equal(h.mod.handleInstallPermissionReturn(), false);
  assert.equal(h.mod.updateState.needsInstallPermission, true);
  assert.equal(h.mod.updateState.stage, 'failed');
  assert.equal(h.installed.length, 0);

  // Returning after granting permission via settings button auto-resumes install once (reusing cached APK)
  assert.equal(h.mod.openInstallPermissionSettings(), true);
  h.setCanInstallPackages(true);
  assert.equal(h.mod.handleInstallPermissionReturn(), true);
  // Second onShow (e.g. App.onShow + dialog.onShow firing back-to-back) must be idempotent
  assert.equal(h.mod.handleInstallPermissionReturn(), false);
  await new Promise(resolve => setTimeout(resolve, 0));
  assert.equal(h.downloads.length, 1);
  assert.deepEqual(h.installed, ['/sandbox/cache/wms-update-v208.apk']);
  assert.equal(h.mod.updateState.needsInstallPermission, false);
  assert.equal(h.mod.updateState.error, '');
  assert.equal(h.mod.updateState.stage, 'prompt');

  // Manual permission grant without clicking settings button clears stale permission error without unsolicited install
  h.setCanInstallPackages(false);
  await h.mod.startApkDownloadAndInstall();
  assert.equal(h.mod.updateState.needsInstallPermission, true);
  assert.equal(h.mod.updateState.stage, 'failed');
  h.setCanInstallPackages(true);
  assert.equal(h.mod.handleInstallPermissionReturn(), false);
  assert.equal(h.mod.updateState.needsInstallPermission, false);
  assert.equal(h.mod.updateState.error, '');
  assert.equal(h.mod.updateState.stage, 'prompt');
  assert.equal(h.installed.length, 1);
});

test('non-permission installApk failure does not auto-clear or loop on unrelated onShow', async () => {
  const h = buildUpdateHarness({ versionCode: 207, versionName: '2.0.7' });
  h.setCanInstallPackages(true);
  h.setInstallResult({ ok: false, errMsg: 'FileProvider error' });
  const expectedSha = '2'.repeat(64);
  const p = h.mod.checkForAppUpdate(true);
  h.requests[0].success({
    statusCode: 200,
    data: {
      code: 200,
      msg: '成功',
      data: {
        has_update: true,
        update_mode: 'optional',
        latest_version_name: '2.0.8',
        latest_version_code: 208,
        title: '安装失败保护',
        release_notes: '验证防循环',
        download_url: '/app/version/download?id=507f1f77bcf86cd799439016&v=208',
        file_size: 4096,
        sha256: expectedSha,
      },
    },
  });
  await p;

  h.setFileInfo(() => ({ digest: expectedSha, size: 4096 }));
  const run = h.mod.startApkDownloadAndInstall();
  h.downloads[0].succeed('/sandbox/cache/wms-update-v208.apk');
  await run;
  assert.equal(h.mod.updateState.stage, 'failed');
  assert.equal(h.mod.updateState.needsInstallPermission, true);
  assert.match(h.mod.updateState.error, /FileProvider error/);

  // Unrelated onShow must preserve the real error message and not loop
  assert.equal(h.mod.handleInstallPermissionReturn(), false);
  assert.equal(h.mod.updateState.stage, 'failed');
  assert.match(h.mod.updateState.error, /FileProvider error/);
  assert.equal(h.installed.length, 1);
});

test('update dialog uses valid Cool UI button props and Android install helper includes settings fallbacks', () => {
  const dialogSource = read('pages/update/dialog.uvue');
  assert.doesNotMatch(dialogSource, /type="warning"/, 'cl-button only supports type="warn", not "warning"');
  assert.doesNotMatch(dialogSource, /<cl-button[^>]*\bplain\b/, 'cl-button does not support plain prop');
  assert.match(dialogSource, /type="warn"/);
  assert.match(dialogSource, /type="light"/);
  assert.match(dialogSource, /onShow\(\(\)\s*=>\s*\{\s*handleInstallPermissionReturn\(\);/);
  assert.match(dialogSource, /继续安装/);

  const androidInstallSource = read('utils/android-install.ts');
  assert.match(androidInstallSource, /ACTION_MANAGE_UNKNOWN_APP_SOURCES/);
  assert.match(androidInstallSource, /ACTION_APPLICATION_DETAILS_SETTINGS/);
  assert.match(androidInstallSource, /ACTION_SECURITY_SETTINGS/);
});
