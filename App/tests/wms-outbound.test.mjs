import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import { test } from 'node:test';
import { stripImports } from './helpers/source.mjs';

const read = (relative) => readFileSync(new URL(`../${relative}`, import.meta.url), 'utf8');
const strip = (source) => stripTypeScriptTypes(stripImports(source).replace(/^export /gm, ''), { mode: 'strip' });
const parseToObject = (value) => JSON.parse(JSON.stringify(value ?? {}));
function service(request = async () => null) {
  return new Function('request', 'parseToObject', `${strip(read('services/outbound.ts'))}\nreturn { outboundQuery, extractScanOrderCode, getOutboundPage, getExactOutboundOrder, getOutboundMaterials, getOutboundCustomerMaterials, searchMaterialsForReceipt, submitOutboundReceipt, updateOutboundDispatch, getOutboundSummary, normalizeOutboundMaterial, normalizeOutboundOrder, outboundLineAmount, summarizeOutbound, outboundDateTimestamp };`)(request, parseToObject);
}
function deferred() { let resolve, reject; const promise = new Promise((yes, no) => { resolve = yes; reject = no; }); return { promise, resolve, reject }; }

test('outbound page uses two-state query contract and preserves nullable monetary data', async () => {
  let request;
  const api = service(async (value) => { request = value; return { total: 1, list: [{ id: 'a', code: 'CK-1', status: '已出库', finance_status: 'pending_review', delivery_has_mark: true, annex: ['outbound/receipt/1.jpg'], total_amount: null, operating_entity_id: 'oe-1', operating_entity_name: '正时机械有限公司', operating_entity_short_name: '正时机械' }] }; });
  const query = api.outboundQuery();
  query.customer_id = 'customer-1'; query.operating_entity_id = 'oe-1'; query.status = '已出库'; query.code = 'CK';
  const result = await api.getOutboundPage(query);
  assert.equal(request.url, '/outbound/page');
  assert.equal('is_pack' in request.data, false); assert.equal('is_weigh' in request.data, false);
  assert.equal(request.data.pending_finance, 0);
  assert.equal(request.data.status, '已出库'); assert.equal(request.data.customer_id, 'customer-1');
  assert.equal(request.data.operating_entity_id, 'oe-1');
  assert.equal(result.list[0].total_amount, null);
  assert.equal(result.list[0].finance_status, 'pending_review');
  assert.equal(result.list[0].delivery_has_mark, true);
  assert.equal(result.list[0].operating_entity_id, 'oe-1');
  assert.equal(result.list[0].operating_entity_name, '正时机械有限公司');
  assert.equal(result.list[0].operating_entity_short_name, '正时机械');
  assert.deepEqual(result.list[0].annex, ['outbound/receipt/1.jpg']);
  assert.equal(api.normalizeOutboundOrder({ total_amount: 0 }).total_amount, 0);
  assert.deepEqual(await service(async () => ({ total: 0, list: null })).getOutboundPage(query), { total: 0, list: [] });
  await assert.rejects(service(async () => ({ total: 1, list: {} })).getOutboundPage(query), /格式异常/);
});

test('scan code extraction, customer materials, and receipt submission match backend contract', async () => {
  const calls = [];
  const api = service(async (req) => {
    calls.push(req);
    if (req.url === '/outbound/customer-materials') {
      return [{ material_id: 'm1', name: '螺栓', model: 'M8x30', unit: '个', delivery_count: 3 }];
    }
    return null;
  });
  assert.equal(api.extractScanOrderCode('  D-20261223-001  '), 'D-20261223-001');
  assert.equal(api.extractScanOrderCode('\uFEFF D-20261223-001 \r\n'), 'D-20261223-001');
  assert.equal(api.extractScanOrderCode('https://wms.example/sign?code=D-20261223-002&foo=1'), 'D-20261223-002');
  assert.equal(api.extractScanOrderCode('https://wms.example/sign?order_code=D-20261223-003#top'), 'D-20261223-003');
  assert.equal(api.extractScanOrderCode('https://wms.example/sign?code=CK%202026-01'), 'CK 2026-01');
  assert.equal(api.extractScanOrderCode('{"code":"D-20261223-004"}'), 'D-20261223-004');
  assert.equal(api.extractScanOrderCode('{"order_code":"CK-20261223-005"}'), 'CK-20261223-005');
  assert.equal(api.extractScanOrderCode('{"foo":"bar"}'), '');
  assert.equal(api.extractScanOrderCode('出库单号：D-20261223-006\n客户：正时机械'), 'D-20261223-006');
  assert.equal(api.extractScanOrderCode('送货单号: CK-2026-007'), 'CK-2026-007');
  assert.equal(api.extractScanOrderCode('D-20261223-008\n随货同行联'), 'D-20261223-008');
  assert.equal(api.extractScanOrderCode('https://www.baidu.com/'), '');
  assert.equal(api.extractScanOrderCode('wxp://f2f0abc123'), '');
  assert.equal(api.extractScanOrderCode('WIFI:S:office;T:WPA;P:123;;'), '');
  assert.equal(api.extractScanOrderCode('   '), '');

  const frequent = await api.getOutboundCustomerMaterials('507f1f77bcf86cd799439011', 'M8', 20);
  assert.equal(frequent.length, 1);
  assert.equal(frequent[0].material_id, 'm1');
  assert.equal(frequent[0].delivery_count, 3);
  assert.equal(calls[0].url, '/outbound/customer-materials');
  assert.deepEqual(calls[0].data, { customer_id: '507f1f77bcf86cd799439011', keyword: 'M8', limit: 20 });

  await api.submitOutboundReceipt({
    code: 'D-20261223-001',
    revision_no: 2,
    receipt_time: 1700000000,
    annex: ['outbound/receipt/20261223/a.jpg'],
    materials: [{ material_id: 'm1', quantity: 10 }],
    delivery_has_mark: true,
    delivery_remark: '现场少发2个'
  });
  assert.equal(calls[1].url, '/outbound/receipt');
  assert.equal(calls[1].method, 'PATCH');
  assert.equal(calls[1].data.delivery_has_mark, true);
  assert.deepEqual(calls[1].data.materials, [{ material_id: 'm1', quantity: 10 }]);

  await api.updateOutboundDispatch({
    code: 'D-20261223-001',
    revision_no: 2,
    type: '销售出库',
    customer_id: '507f1f77bcf86cd799439011',
    operating_entity_id: '507f1f77bcf86cd799439022',
    departure_time: '2023-11-15',
    remark: '修正发货物料数量',
    materials: [{ material_id: 'm1', quantity: 8 }]
  });
  assert.equal(calls[2].url, '/outbound/dispatch');
  assert.equal(calls[2].method, 'PATCH');
  assert.equal(calls[2].data.operating_entity_id, '507f1f77bcf86cd799439022');
  assert.equal(calls[2].data.remark, '修正发货物料数量');
  assert.deepEqual(calls[2].data.materials, [{ material_id: 'm1', quantity: 8 }]);
});

test('exact order lookup rejects a partial-code match, searches remaining pages, and falls back to case-insensitive match', async () => {
  const pages = [];
  const api = service(async ({ data }) => {
    pages.push(data.page);
    return data.page === 1 ? { total: 51, list: [{ id: 'other', code: 'CK-10' }] } : { total: 51, list: [{ id: 'wanted', code: 'CK-1' }] };
  });
  assert.equal((await api.getExactOutboundOrder('CK-1')).id, 'wanted');
  assert.deepEqual(pages, [1, 2]);
  assert.equal(await service(async () => ({ total: 1, list: [{ code: 'CK-10' }] })).getExactOutboundOrder('CK-1'), null);

  let calledForBlank = false;
  assert.equal(await service(async () => { calledForBlank = true; return { total: 1, list: [] }; }).getExactOutboundOrder('   '), null);
  assert.equal(calledForBlank, false);

  const ciApi = service(async () => ({ total: 2, list: [{ id: 'partial', code: 'D-20261223-0010' }, { id: 'matched', code: 'D-20261223-001' }] }));
  assert.equal((await ciApi.getExactOutboundOrder('d-20261223-001')).id, 'matched');
});

test('material arrays keep historical rows, material IDs and business ordering', async () => {
  const api = service(async ({ url, data }) => {
    assert.equal(url, '/outbound/materials'); assert.equal(data.order_code, 'CK-1');
    return [{ id: 'b', index: 2, name: '旧名称', material_id: 'm2', price: 0, quantity: 5 }, { id: 'a', index: 1, price: 1.25, quantity: 2 }];
  });
  const rows = await api.getOutboundMaterials('CK-1');
  assert.deepEqual(rows.map(row => row.id), ['a', 'b']);
  assert.equal(rows[1].name, '旧名称'); assert.equal(rows[1].material_id, 'm2');
  assert.equal(api.outboundLineAmount(rows[0]), 2.5); assert.equal(api.outboundLineAmount(rows[1]), 0);
  assert.equal(api.outboundLineAmount(api.normalizeOutboundMaterial({ quantity: 2 })), null);
  assert.deepEqual(await service(async () => null).getOutboundMaterials('CK-1'), []);
});

test('report sums material amounts and keeps unlike quantity units separate', async () => {
  let request;
  const api = service(async (value) => { request = value; return [
    { id: 'a', code: 'CK-1', receipt_date: 30, departure_date: 10, quantity: 2, price: 1.5, unit: '件' },
    { id: 'b', code: 'CK-1', receipt_date: 30, departure_date: 10, quantity: 0.5, price: 10, unit: '千克' },
    { id: 'c', code: 'CK-2', receipt_date: 50, departure_date: 20, quantity: 3, price: 0.2, unit: '件' }
  ]; });
  const rows = await api.getOutboundSummary('customer-1', '2026-11-01', '2026-11-30');
  assert.equal(request.url, '/outbound/summary');
  assert.deepEqual(request.data, { customer_id: 'customer-1', start_date: '2026-11-01', end_date: '2026-11-30' });
  assert.equal(rows[0].receipt_date, 50); assert.equal(rows[0].departure_date, 20);
  const summary = api.summarizeOutbound(rows);
  assert.equal(summary.orderCount, 2); assert.equal(summary.lineCount, 3); assert.equal(summary.amount, 8.6);
  assert.deepEqual(summary.units, [{ unit: '件', quantity: 5 }, { unit: '千克', quantity: 0.5 }]);
  const missing = api.summarizeOutbound([api.normalizeOutboundMaterial({ order_code: 'CK-3', quantity: null, price: 1 })]);
  assert.equal(missing.amount, null); assert.equal(missing.hasMissingQuantity, true); assert.deepEqual(missing.units, []);
});

test('date parsing rejects rollover and supplies UTC+8 Beijing day boundary seconds', () => {
  const api = service();
  assert.equal(api.outboundDateTimestamp('2026-02-30'), 0);
  assert.equal(api.outboundDateTimestamp(''), 0);
  const ts = api.outboundDateTimestamp('2026-09-16');
  const beijing = new Date((ts + 8 * 3600) * 1000);
  assert.equal(beijing.getUTCFullYear(), 2026);
  assert.equal(beijing.getUTCMonth(), 8);
  assert.equal(beijing.getUTCDate(), 16);
  assert.equal(beijing.getUTCHours(), 0);
});

function orderPage(getOutboundPage, permissions = ['outbound:price:view', 'outbound:order:receipt'], extra = {}) {
  const rawScript = read('components/wms/OutboundOrderPanel.uvue').match(/<script setup lang="ts">([\s\S]*?)<\/script>/)[1];
  const source = rawScript
    .replace(/\/\/ #ifdef H5[\s\S]*?\/\/ #endif/g, '')
    .replace(/\/\/ #(?:ifndef|endif).*/g, '');
  const events = new Map();
  const svc = service();
  const uniMock = {
    $on: (name, callback) => events.set(name, callback),
    $off: name => events.delete(name),
    showToast: () => {},
    showLoading: () => {},
    hideLoading: () => {},
    showModal: () => {},
    scanCode: () => {},
    getAppAuthorizeSetting: () => ({ cameraAuthorized: 'authorized' }),
    openAppAuthorizeSetting: () => {},
    ...(extra.uni || {})
  };
  const dependencies = {
    ref: value => ({ value }), computed: fn => ({ get value() { return fn(); } }), watch: () => {},
    defineOptions: () => {}, defineProps: () => ({ embedded: false, active: true, showTick: 0, activeOrderCode: '', externalCustomerTick: 0, externalCustomerId: '', externalCustomerName: '', externalMaterialTick: 0, externalMaterialModel: '', ...(extra.props || {}) }),
    defineEmits: () => extra.emit || (() => {}),
    errorMessage: (error, fallback) => error.message || fallback,
    getSafeAreaHeight: () => 24,
    router: extra.router || { push: () => {}, to: () => {}, back: () => {} },
    useStore: () => ({ user: { hasCredential: () => true, canAccess: () => true, hasPermission: code => permissions.includes(code) } }), parseToObject,
    extractScanOrderCode: svc.extractScanOrderCode,
    getExactOutboundOrder: extra.getExactOutboundOrder || (async () => null),
    getOutboundPage, outboundQuery: svc.outboundQuery,
    companyNameValue: value => value, formatDateValue: value => value, formatShortDateValue: value => value, formatMoneyValue: value => value,
    uni: uniMock,
    onMounted: () => {}, onUnmounted: () => {}, onShow: () => {}, onUnload: () => {}, onBackPress: () => {},
    dismissActivePopup: () => false, clearPopupBackForPage: () => {},
  };
  const factory = new Function('dependencies', `const { ${Object.keys(dependencies).join(', ')} } = dependencies;\n${strip(source)}\nreturn { code, statusFilter, customerID, customerName, materialModel, materialPickerKey, canViewPrice, canReceipt, orders, total, error, currentPage, loading, refreshing, scanning, localDrawerOpen, localDrawerCode, localDrawerHighlight, localDrawerIndex, load, searchNow, selectStatus, clearCustomer, clearMaterial, reset, onCodeChange, scheduleSearch, stopTimer, clearSession, openOrder, stepLocalDrawer, scanOrderCode, handleScannedCode, handleScanFailed, events: null };`);
  return factory(dependencies);
}

test('a delayed previous search cannot replace the new filter result', async () => {
  const oldRequest = deferred(), newRequest = deferred();
  const requests = [];
  const page = orderPage(query => { requests.push(query); return query.code === 'NEW' ? newRequest.promise : oldRequest.promise; });
  const oldLoad = page.load();
  page.code.value = 'NEW'; page.scheduleSearch(); page.stopTimer();
  const newLoad = page.load();
  newRequest.resolve({ total: 1, list: [{ id: 'new', code: 'NEW' }] }); await newLoad;
  oldRequest.resolve({ total: 1, list: [{ id: 'old', code: 'OLD' }] }); await oldLoad;
  assert.deepEqual(page.orders.value.map(row => row.id), ['new']);
  assert.equal(requests[1].page, 1); assert.equal(page.loading.value, false);
});

test('failed page switching retries the same page and logout invalidates in-flight results', async () => {
  const calls = [];
  let failOnce = true;
  const late = deferred();
  const page = orderPage(async query => {
    calls.push(query.page);
    if (query.page === 1) return { total: 60, list: [{ id: 'a' }] };
    if (failOnce) { failOnce = false; throw new Error('network'); }
    if (query.page === 2) return { total: 60, list: [{ id: 'a' }, { id: 'b' }] };
    return late.promise;
  });
  await page.load(1); await page.load(2);
  assert.equal(page.error.value, 'network'); assert.deepEqual(page.orders.value, []);
  await page.load(page.currentPage.value);
  assert.deepEqual(calls, [1, 2, 2]); assert.deepEqual(page.orders.value.map(row => row.id), ['a', 'b']);
  const pending = page.load(3); page.clearSession(); late.resolve({ total: 60, list: [{ id: 'secret' }] }); await pending;
  assert.deepEqual(page.orders.value, []); assert.equal(page.total.value, 0);
});

test('debounced typing preserves existing list without empty flash and reset suppresses duplicate watch search', async () => {
  let calls = 0;
  const page = orderPage(async () => {
    calls += 1;
    return { total: 1, list: [{ id: `row-${calls}`, code: 'CK-1' }] };
  });
  await page.load(1);
  assert.equal(page.orders.value.length, 1);

  // scheduleSearch cancels old in-flight state but keeps existing rows visible during debounce
  page.code.value = 'CK';
  page.scheduleSearch();
  assert.equal(page.orders.value.length, 1);
  page.stopTimer();

  // searchNow does not misuse pull-down refreshing flag
  page.searchNow();
  assert.equal(page.refreshing.value, false);
  await Promise.resolve();
  await Promise.resolve();
  const callsBeforeReset = calls;

  // reset sets code="" and ignores the matching watch callback so only one search runs
  page.code.value = 'CK';
  page.reset();
  page.onCodeChange('');
  page.stopTimer();
  await Promise.resolve();
  await Promise.resolve();
  assert.equal(calls, callsBeforeReset + 1);
});

test('price visibility is hidden for warehouse/delivery role and receipt page contains no price labels', () => {
  const deliveryPage = orderPage(async () => ({ total: 0, list: [] }), ['outbound:order:list', 'outbound:order:receipt']);
  assert.equal(deliveryPage.canViewPrice.value, false);
  assert.equal(deliveryPage.canReceipt.value, true);

  const financePage = orderPage(async () => ({ total: 0, list: [] }), ['outbound:order:list', 'outbound:order:finance_approve']);
  assert.equal(financePage.canViewPrice.value, true);

  const receiptTemplate = read('pages/outbound/receipt.uvue').split('<script')[0];
  assert.doesNotMatch(receiptTemplate, /单价|总金额|小计|¥/);

  const editTemplate = read('pages/outbound/edit.uvue').split('<script')[0];
  assert.doesNotMatch(editTemplate, /单价|总金额|小计|¥/);

  const receiptSrc = read('pages/outbound/receipt.uvue');
  const editSrc = read('pages/outbound/edit.uvue');
  assert.doesNotMatch(receiptSrc, /quantity_text:\s*"1"/);
  assert.doesNotMatch(editSrc, /quantity_text:\s*"1"/);
  assert.match(receiptSrc, /quantity_text:\s*""/);
  assert.match(editSrc, /quantity_text:\s*""/);

  const panelTemplate = read('components/wms/OutboundOrderPanel.uvue').split('<script')[0];
  assert.match(panelTemplate, /@tap="scanOrderCode"/);
  assert.doesNotMatch(panelTemplate, /v-if="canReceipt"[\s\S]{0,120}@tap="scanOrderCode"/);
});

test('scan lookup shows loading, opens detail without list model filter, backfills on miss, and handles permission denial', async () => {
  const trace = [];
  const pushed = [];
  const emitted = [];
  const queries = [];
  const pendingExact = deferred();
  let nextExact = null;
  let cameraAuthorized = 'authorized';
  let settingsOpened = 0;

  const page = orderPage(
    async query => {
      queries.push(query);
      return { total: 0, list: [] };
    },
    ['outbound:order:list'],
    {
      emit: name => emitted.push(name),
      router: { push: opts => { trace.push('push'); pushed.push(opts); } },
      getExactOutboundOrder: code => {
        trace.push(`lookup:${code}`);
        if (nextExact === 'DEFER') return pendingExact.promise;
        return typeof nextExact === 'function' ? nextExact(code) : Promise.resolve(nextExact);
      },
      uni: {
        showLoading: () => trace.push('showLoading'),
        hideLoading: () => trace.push('hideLoading'),
        showToast: opts => trace.push(`toast:${opts.title}`),
        getAppAuthorizeSetting: () => ({ cameraAuthorized }),
        openAppAuthorizeSetting: () => { settingsOpened += 1; },
        showModal: opts => {
          trace.push(`modal:${opts.title}`);
          opts.success?.({ confirm: true });
        },
        scanCode: opts => {
          trace.push('scanCode');
          opts.fail?.({});
        }
      }
    }
  );

  // 1. Unrelated URL is rejected locally without hitting API or loading
  await page.handleScannedCode('https://www.baidu.com/');
  assert.deepEqual(trace, ['toast:未识别到有效出库单号']);
  trace.length = 0;

  // 2. Exact match hides loading before opening left drawer and omits unrelated list material filter
  page.materialModel.value = 'RGV-01';
  nextExact = { id: 'o1', code: 'D-20261223-001', status: '已出库' };
  await page.handleScannedCode('出库单号：D-20261223-001');
  assert.deepEqual(trace, ['showLoading', 'lookup:D-20261223-001', 'hideLoading']);
  assert.equal(pushed.length, 0, 'exact scan opens left drawer instead of navigating away');
  assert.equal(page.localDrawerOpen.value, true);
  assert.equal(page.localDrawerCode.value, 'D-20261223-001');
  assert.equal(page.localDrawerHighlight.value, '');
  assert.equal(page.scanning.value, false);
  trace.length = 0;

  // 3. Miss backfills scanned code into search, resets extra filters, and hides loading before toast
  page.statusFilter.value = '已出库';
  page.customerID.value = 'c1';
  page.customerName.value = '客户A';
  page.materialModel.value = 'RGV-01';
  nextExact = null;
  await page.handleScannedCode('D-20261223-999');
  assert.equal(page.code.value, 'D-20261223-999');
  assert.equal(page.statusFilter.value, '');
  assert.equal(page.customerID.value, '');
  assert.equal(page.materialModel.value, '');
  assert.ok(emitted.includes('filters-reset'));
  assert.equal(queries.at(-1).code, 'D-20261223-999');
  assert.deepEqual(trace, [
    'showLoading',
    'lookup:D-20261223-999',
    'hideLoading',
    'toast:未精确匹配 D-20261223-999，已填入搜索框'
  ]);
  // Suppressed watch callback does not trigger a duplicate debounced search
  page.onCodeChange('D-20261223-999');
  page.stopTimer();
  trace.length = 0;

  // 4. In-flight guard ignores duplicate scan and logout cancels stale lookup cleanly
  nextExact = 'DEFER';
  const inflight = page.handleScannedCode('D-20261223-002');
  assert.equal(page.scanning.value, true);
  await page.handleScannedCode('D-20261223-003'); // ignored while scanning
  assert.deepEqual(trace, ['showLoading', 'lookup:D-20261223-002']);
  page.clearSession();
  assert.equal(page.scanning.value, false);
  assert.equal(page.localDrawerOpen.value, false);
  pendingExact.resolve({ id: 'late', code: 'D-20261223-002' });
  await inflight;
  assert.equal(page.localDrawerOpen.value, false, 'stale scan after logout must not open drawer');
  assert.deepEqual(trace, ['showLoading', 'lookup:D-20261223-002', 'hideLoading']);
  trace.length = 0;

  // 5. Camera cancel (authorized) is silent; permission denied guides user to system settings
  cameraAuthorized = 'authorized';
  page.handleScanFailed();
  assert.deepEqual(trace, []);
  cameraAuthorized = 'denied';
  page.scanOrderCode();
  page.scanOrderCode(); // immediate double-tap debounced
  assert.deepEqual(trace, ['scanCode', 'modal:需要相机权限']);
  assert.equal(settingsOpened, 1);
});

test('outbound order header omits redundant label and count, uses compact icon buttons, fixed footer pager, and left drawer', () => {
  const orderSource = read('components/wms/OutboundOrderPanel.uvue');
  const orderTemplate = orderSource.split('<script')[0];
  assert.doesNotMatch(orderTemplate, /出库单号/);
  assert.doesNotMatch(orderTemplate, /张单据/);
  assert.match(orderTemplate, /:compact-header="true"/);
  assert.match(orderTemplate, /:has-footer="total > 0"/);
  assert.match(orderTemplate, /:active="embedded \? '\/pages\/outbound\/order' : ''"/);
  assert.match(orderTemplate, /<template #footer>[\s\S]*?<cl-pagination\b/);
  assert.match(orderTemplate, /<OutboundDetailDrawer\b/);
  assert.match(orderTemplate, /name="search-line"/);
  assert.match(orderTemplate, /name="qr-scan-2-line"/);
  assert.doesNotMatch(orderTemplate, />搜索</);
  assert.doesNotMatch(orderTemplate, />扫码</);
  assert.doesNotMatch(orderTemplate, />详情</);
  assert.doesNotMatch(orderSource, /\.order-row-3\s*\{[^}]*border-top:/);
  assert.match(orderSource, /\.order-amount-num\s*\{[\s\S]*?font-size:\s*21px;/);
  assert.match(orderSource, /\.order-search-icon-btn\s*\{[\s\S]*?rgba\(6,\s*78,\s*59,\s*0\.52\)/);

  const materialTemplate = read('components/wms/MaterialPanel.uvue').split('<script')[0];
  assert.match(materialTemplate, /:active="embedded \? '\/pages\/material\/index' : ''"/);

  const dayApi = new Function(`${strip(read('.cool/utils/day.ts'))}\nreturn { dayUts };`)();
  assert.deepEqual(dayApi.dayUts('2000-01-01 00:00:00').toArray(), [2000, 1, 1, 0, 0, 0]);
  assert.deepEqual(dayApi.dayUts('2050-12-31 23:59:59').toArray(), [2050, 12, 31, 23, 59, 59]);
  assert.equal(dayApi.dayUts('2026-09-01').format('YYYY-MM-DD'), '2026-09-01');
  assert.equal(dayApi.dayUts('2026-9-1').format('YYYY-MM-DD'), '2026-09-01');
  assert.equal(dayApi.dayUts('2026-01-31').endOf('month').format('YYYY-MM-DD'), '2026-01-31');
  assert.equal(dayApi.dayUts('2024-02-15').endOf('month').format('YYYY-MM-DD'), '2024-02-29');
  assert.equal(dayApi.dayUts('2000-01-01').isLeapYear(), true);
  assert.equal(dayApi.dayUts('1900-01-01').isLeapYear(), false);

  const unitSource = read('.cool/utils/unit.ts').replace(/\/\/ #ifdef MP[\s\S]*?\/\/ #endif/g, '').replace(/\/\/ #(ifndef|endif).*/g, '');
  const unitApi = new Function('uni', `${strip(unitSource)}\nreturn { getUnit };`)({ rpx2px: v => v / 2 });
  assert.equal(unitApi.getUnit(''), null);
  assert.equal(unitApi.getUnit('   '), null);
  assert.equal(unitApi.getUnit('80%'), '80%');
  assert.equal(unitApi.getUnit(300), '300px');

  const selectDateScript = read('uni_modules/cool-ui/components/cl-select-date/cl-select-date.uvue').match(/<script setup lang="ts">([\s\S]*?)<\/script>/)[1];
  const emitted = [];
  const props = {
    pt: {}, modelValue: '2026-09-01', values: [], headers: ['年', '月', '日', '时', '分', '秒'],
    title: '签收起始日期', placeholder: '请选择', showTrigger: true, disabled: false,
    confirmText: '确定', showConfirm: true, cancelText: '取消', showCancel: true,
    labelFormat: 'YYYY-MM-DD', valueFormat: 'YYYY-MM-DD', start: '2000-01-01 00:00:00',
    end: '2050-12-31 23:59:59', type: 'date', rangeable: false,
    startPlaceholder: '开始日期', endPlaceholder: '结束日期', rangeSeparator: ' 至 ',
    showShortcuts: true, shortcuts: []
  };
  const datePicker = new Function(
    'ref', 'computed', 'watch', 'defineOptions', 'defineProps', 'defineEmits', 'defineExpose',
    'dayUts', 'isDark', 'isEmpty', 'isNull', 'parsePt', 'parseToObject', 't', 'useUi', 'config',
    `${strip(selectDateScript)}\nreturn { columns, indexes, text, visible, open, onChange, confirm, clear };`
  )(
    value => ({ value }), fn => ({ get value() { return fn(); } }),
    (src, cb, opts) => { if (opts?.immediate) cb(src.value); },
    () => {}, () => props, () => (event, payload) => emitted.push([event, payload]), () => {},
    dayApi.dayUts, { value: false }, v => v == null || v === '' || (Array.isArray(v) && v.length === 0),
    v => v == null, v => v ?? {}, parseToObject, v => v, () => ({ showToast: () => {} }),
    { startDate: '2000-01-01 00:00:00', endDate: '2050-12-31 23:59:59' }
  );
  assert.equal(datePicker.text.value, '2026-09-01');
  assert.equal(datePicker.columns.value.length, 3);
  assert.equal(datePicker.indexes.value.length, 3);
  datePicker.open();
  assert.equal(datePicker.visible.value, true);
  datePicker.onChange([2026, 2, 31]);
  assert.deepEqual(datePicker.indexes.value, [26, 1, 27]);
  datePicker.confirm();
  assert.deepEqual(emitted.slice(0, 2), [['update:modelValue', '2026-02-28'], ['change', '2026-02-28']]);
  assert.equal(datePicker.text.value, '2026-02-28');
  assert.equal(datePicker.visible.value, false);
});
