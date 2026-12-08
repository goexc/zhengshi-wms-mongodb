import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import { test } from 'node:test';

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

  const appVer = buildAppVersionModule(platform, { appVersion: versionName, appVersionCode: String(versionCode) });
  const source = read('services/update.ts')
    .replace(/\/\/ #ifndef APP-ANDROID[\s\S]*?\/\/ #endif/g, '');

  const uni = {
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
      getFileInfo: opts => {
        const res = fileInfoHandler(opts.filePath, opts.digestAlgorithm);
        if (res && !res.fail) {
          opts.success?.({ digest: res.digest, size: res.size });
        } else {
          opts.fail?.({ errMsg: 'file not found' });
        }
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

  class FixedDate extends Date {
    static now() { return currentNow; }
  }

  const mod = new Function(
    'reactive', 'parseToObject', 'appId', 'config', 'getLocalAppVersion', 'resolveUpdateDownloadUrl', 'openWeb', 'uni', 'Date',
    `${compile(source)}
     return {
       updateState, normalizeAppUpdateInfo, shouldSuppressOptionalPrompt, cleanupStaleCachedApk,
       isValidSha256, isDigestAndSizeValid, checkForAppUpdate, openUpdateDialog, closeUpdateDialog,
       markUpdateDialogClosed, ensureForceUpdateGuard,
       dismissOptionalUpdate, cancelApkDownload, openBrowserDownloadFallback, startApkDownloadAndInstall,
       STORAGE_KEY_DISMISSED, STORAGE_KEY_CACHED_APK, UPDATE_CHECK_THROTTLE_MS,
       UPDATE_CHECK_FAILURE_BACKOFF_MS, UPDATE_DISMISS_COOLDOWN_MS
     };`
  )(
    obj => obj,
    plain,
    '__UNI__F188260',
    { baseUrl: 'https://wmsx.api.goexc.cn:1443', version: versionName },
    appVer.getLocalAppVersion,
    appVer.resolveUpdateDownloadUrl,
    url => { openedWeb.push(url); return true; },
    uni,
    FixedDate
  );

  return {
    mod, storage, requests, downloads, installed, unlinked, toasts, openedWeb, dialogs,
    advance: ms => { currentNow += ms; },
    setFileInfo: fn => { fileInfoHandler = fn; },
    setInstallResult: res => { installResult = res; },
  };
}

test('manifest.json version matches App/config/index.ts fallback version', () => {
  const manifest = JSON.parse(read('manifest.json'));
  const configSource = read('config/index.ts');
  assert.match(configSource, new RegExp(`version:\\s*"${manifest.versionName.replaceAll('.', '\\.')}"`));
  assert.match(configSource, new RegExp(`fallbackVersionCode\\s*=\\s*${manifest.versionCode}\\b`));
  assert.match(configSource, /"\/app\/version\/check"/);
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
  h.downloads[0].emitProgress({ progress: 50, totalBytesWritten: 1024, totalBytesExpectedToWrite: 2048 });
  assert.equal(h.mod.updateState.progress, 50);
  h.downloads[0].succeed('/cache/bad.apk');
  await badRun;
  assert.equal(h.mod.updateState.stage, 'failed');
  assert.deepEqual(h.unlinked, ['/cache/bad.apk']);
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
  h.downloads[0].succeed('/cache/good-205.apk');
  await dl;
  assert.deepEqual(h.unlinked, ['/cache/stale-204.apk']);
  assert.deepEqual(h.installed, ['/cache/good-205.apk']);
});
