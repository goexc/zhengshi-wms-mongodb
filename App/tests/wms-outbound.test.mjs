import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import { test } from 'node:test';
import { stripImports } from './helpers/source.mjs';

const read = (relative) => readFileSync(new URL(`../${relative}`, import.meta.url), 'utf8');
const strip = (source) => stripTypeScriptTypes(stripImports(source).replace(/^export /gm, ''), { mode: 'strip' });
const parseToObject = (value) => JSON.parse(JSON.stringify(value ?? {}));
function service(request = async () => null) {
  return new Function('request', 'parseToObject', `${strip(read('services/outbound.ts'))}\nreturn { outboundQuery, getOutboundPage, getExactOutboundOrder, getOutboundMaterials, getOutboundSummary, normalizeOutboundMaterial, normalizeOutboundOrder, outboundLineAmount, summarizeOutbound, outboundDateTimestamp };`)(request, parseToObject);
}
function deferred() { let resolve, reject; const promise = new Promise((yes, no) => { resolve = yes; reject = no; }); return { promise, resolve, reject }; }

test('outbound page preserves unrestricted packing filters and nullable monetary data', async () => {
  let request;
  const api = service(async (value) => { request = value; return { total: 1, list: [{ id: 'a', code: 'CK-1', total_amount: null }] }; });
  const query = api.outboundQuery();
  query.customer_id = 'customer-1'; query.status = '待出库'; query.code = 'CK';
  const result = await api.getOutboundPage(query);
  assert.equal(request.url, '/outbound/page');
  assert.equal(request.data.is_pack, -1); assert.equal(request.data.is_weigh, -1);
  assert.equal(request.data.status, '待出库'); assert.equal(request.data.customer_id, 'customer-1');
  assert.equal(result.list[0].total_amount, null);
  assert.equal(api.normalizeOutboundOrder({ total_amount: 0 }).total_amount, 0);
  assert.deepEqual(await service(async () => ({ total: 0, list: null })).getOutboundPage(query), { total: 0, list: [] });
  await assert.rejects(service(async () => ({ total: 1, list: {} })).getOutboundPage(query), /格式异常/);
});

test('exact order lookup rejects a partial-code match and searches remaining pages', async () => {
  const pages = [];
  const api = service(async ({ data }) => {
    pages.push(data.page);
    return data.page === 1 ? { total: 51, list: [{ id: 'other', code: 'CK-10' }] } : { total: 51, list: [{ id: 'wanted', code: 'CK-1' }] };
  });
  assert.equal((await api.getExactOutboundOrder('CK-1')).id, 'wanted');
  assert.deepEqual(pages, [1, 2]);
  assert.equal(await service(async () => ({ total: 1, list: [{ code: 'CK-10' }] })).getExactOutboundOrder('CK-1'), null);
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
  const rows = await api.getOutboundSummary('customer-1', 100, 200);
  assert.equal(request.url, '/outbound/summary');
  assert.deepEqual(request.data, { customer_id: 'customer-1', start_date: 100, end_date: 200 });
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

function orderPage(getOutboundPage) {
  const source = read('components/wms/OutboundOrderPanel.uvue').match(/<script setup lang="ts">([\s\S]*?)<\/script>/)[1];
  const events = new Map();
  const dependencies = {
    ref: value => ({ value }), computed: fn => ({ get value() { return fn(); } }), watch: () => {},
    defineOptions: () => {}, defineProps: () => ({ embedded: false, active: true, showTick: 0, externalCustomerTick: 0, externalCustomerId: '', externalCustomerName: '', externalMaterialTick: 0, externalMaterialModel: '' }),
    defineEmits: () => () => {},
    errorMessage: (error, fallback) => error.message || fallback, router: { push: () => {}, to: () => {} },
    useStore: () => ({ user: { hasCredential: () => true, canAccess: () => true } }), parseToObject,
    getOutboundPage, outboundQuery: service().outboundQuery,
    companyNameValue: value => value, formatDateValue: value => value, formatMoneyValue: value => value,
    uni: { $on: (name, callback) => events.set(name, callback), $off: name => events.delete(name) },
    onMounted: () => {}, onUnmounted: () => {}, onShow: () => {}, onUnload: () => {}, onBackPress: () => {},
    dismissActivePopup: () => false, clearPopupBackForPage: () => {},
  };
  const factory = new Function('dependencies', `const { ${Object.keys(dependencies).join(', ')} } = dependencies;\n${strip(source)}\nreturn { code, orders, total, error, currentPage, loading, refreshing, load, searchNow, reset, onCodeChange, scheduleSearch, stopTimer, clearSession, events: null };`);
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

test('outbound order header omits redundant label and count while date utilities parse local dates cleanly', () => {
  const orderTemplate = read('components/wms/OutboundOrderPanel.uvue').split('<script')[0];
  assert.doesNotMatch(orderTemplate, /出库单号/);
  assert.doesNotMatch(orderTemplate, /张单据/);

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
