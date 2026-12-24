import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';
import {transformSync} from 'esbuild';
import * as vue from 'vue';
import {compileScript, parse} from 'vue/compiler-sfc';
import NP from 'number-precision';

function loadTypeScript(path, dependencies = {}) {
  const source = readFileSync(new URL(path, import.meta.url), 'utf8');
  return evaluateTypeScript(source, dependencies);
}

function evaluateTypeScript(source, dependencies = {}) {
  const {code} = transformSync(source, {loader: 'ts', format: 'cjs', target: 'es2020'});
  const module = {exports: {}};
  const evaluate = vm.runInThisContext(`(function(module, exports, require) { ${code}\n})`);
  evaluate(module, module.exports, (name) => {
    assert.ok(name in dependencies, `Unexpected dependency: ${name}`);
    return dependencies[name];
  });
  return module.exports;
}

function mountSfc(path, dependencies, props = {}) {
  const source = readFileSync(new URL(path, import.meta.url), 'utf8');
  const {descriptor} = parse(source, {filename: path});
  const script = compileScript(descriptor, {id: path});
  const resolved = {vue, ...dependencies};
  for (const match of script.content.matchAll(/from\s+["']([^"']+\.vue)["']/g)) {
    resolved[match[1]] = {default: {}};
  }
  const component = evaluateTypeScript(
    script.content.replaceAll('import.meta.env', '({VITE_OSS_DOMAIN: ""})'),
    resolved,
  ).default;
  component.render = () => null;
  const renderer = vue.createRenderer({
    createElement: () => ({}), createText: () => ({}), createComment: () => ({}),
    insert() {}, remove() {}, setText() {}, setElementText() {}, patchProp() {},
    parentNode: () => null, nextSibling: () => null,
  });
  const app = renderer.createApp(component, props);
  const instance = app.mount({});
  return {state: instance.$.setupState, unmount: () => app.unmount()};
}

const settle = async () => { await Promise.resolve(); await vue.nextTick(); };

const outboundEnums = loadTypeScript('../src/enums/outbound.ts');
const inboundEnums = loadTypeScript('../src/enums/inbound.ts');
const timeUtils = loadTypeScript('../src/utils/time.ts');
const rmbUtils = loadTypeScript('../src/utils/rmb.ts', {'number-precision': {__esModule: true, default: NP}});

test('index.vue: tab switching, price_status filter, split date pickers, and reset work with 2-state workflow', async () => {
  const requests = [];
  const warnings = [];
  const instance = mountSfc('../src/views/outbound/receipt/index.vue', {
    '@/enums/outbound.ts': outboundEnums,
    '@/utils/enum.ts': {Sizes: {}, Types: {}},
    '@/store/modules/auth.ts': {useAuthStore: () => ({authButtonListGet: [{perms: 'outbound:price:view'}, {perms: 'outbound:order:dispatch'}]})},
    '@/api/outbound': {
      reqOutboundOrders2: async (params) => {
        requests.push({...params});
        return {code: 200, msg: '成功', data: {list: [], total: 0}};
      },
      reqOutboundOrders: async () => ({code: 200, msg: '成功', data: {list: [], total: 0}}),
      reqOutboundOrderMaterials: async () => ({code: 200, msg: '成功', data: []}),
    },
    'element-plus': {ElMessage: {error() {}, warning: (msg) => warnings.push(msg)}},
    'number-precision': {__esModule: true, default: NP},
    '@/utils/time.ts': timeUtils,
    '@/utils/rmb.ts': rmbUtils,
  });

  try {
    await settle();
    assert.equal(instance.state.activeTab, 'all');
    assert.equal(requests.length, 1);
    assert.equal(requests[0].status, '');
    assert.equal(requests[0].pending_finance, 0);
    assert.equal(requests[0].page, 1);

    await instance.state.switchTab('dispatched');
    assert.equal(requests.at(-1).status, '已出库');
    assert.equal(requests.at(-1).pending_finance, 0);

    await instance.state.switchTab('pending_finance');
    assert.equal(requests.at(-1).status, '已签收');
    assert.equal(requests.at(-1).pending_finance, 1);

    instance.state.form.page = 3;
    instance.state.form.price_status = 'has_unpriced';
    await instance.state.handleSearch();
    assert.equal(requests.at(-1).price_status, 'has_unpriced');
    assert.equal(requests.at(-1).page, 1);

    // 单独选择开始日期 / 结束日期 / 两者组合（北京时间自然日起止）
    instance.state.receiptStartDate = '2026-12-01';
    instance.state.receiptEndDate = '';
    await instance.state.handleSearch();
    assert.equal(requests.at(-1).start_time, timeUtils.parseBeijingDateStartUnix('2026-12-01'));
    assert.equal(requests.at(-1).end_time, 0);

    instance.state.receiptEndDate = '2026-12-23';
    await instance.state.handleSearch();
    assert.equal(requests.at(-1).start_time, timeUtils.parseBeijingDateStartUnix('2026-12-01'));
    assert.equal(requests.at(-1).end_time, timeUtils.parseBeijingDateEndUnix('2026-12-23'));

    // 开始日期晚于结束日期时阻止请求并提示
    const countBeforeInvalid = requests.length;
    instance.state.receiptStartDate = '2026-12-25';
    instance.state.receiptEndDate = '2026-12-23';
    await instance.state.handleSearch();
    assert.equal(requests.length, countBeforeInvalid);
    assert.match(warnings.at(-1), /不能晚于/);

    await instance.state.switchTab('signed');
    assert.equal(instance.state.receiptStartDate, '');
    assert.equal(instance.state.receiptEndDate, '');
    assert.equal(requests.at(-1).status, '已签收');
    assert.equal(requests.at(-1).pending_finance, 0);

    instance.state.receiptStartDate = '2026-12-10';
    await instance.state.reset();
    assert.equal(instance.state.receiptStartDate, '');
    assert.equal(instance.state.receiptEndDate, '');
    assert.equal(requests.at(-1).price_status, '');
    assert.equal(requests.at(-1).status, '已签收');
    assert.equal(requests.at(-1).start_time, 0);
    assert.equal(requests.at(-1).end_time, 0);
  } finally {
    instance.unmount();
  }
});

test('index.vue: unpriced tag applies only to receivable types and finance/revise dialogs open cleanly', async () => {
  const instance = mountSfc('../src/views/outbound/receipt/index.vue', {
    '@/enums/outbound.ts': outboundEnums,
    '@/utils/enum.ts': {Sizes: {}, Types: {}},
    '@/store/modules/auth.ts': {useAuthStore: () => ({authButtonListGet: [{perms: 'outbound:price:view'}]})},
    '@/api/outbound': {
      reqOutboundOrders2: async () => ({code: 200, msg: '成功', data: {list: [], total: 0}}),
      reqOutboundOrders: async () => ({code: 200, msg: '成功', data: {list: [], total: 0}}),
    },
    'element-plus': {ElMessage: {error() {}, warning() {}}},
    'number-precision': {__esModule: true, default: NP},
    '@/utils/time.ts': timeUtils,
    '@/utils/rmb.ts': rmbUtils,
  });

  try {
    await settle();
    const {state} = instance;
    assert.equal(state.activeTab, 'all');
    assert.equal(state.hasUnpricedMaterial({
      type: '销售出库',
      materials: [{price: 12, quantity: 2}, {price: 0, quantity: 5}],
    }), true);
    assert.equal(state.hasUnpricedMaterial({
      type: '样品出库',
      materials: [{price: 0, quantity: 1}],
    }), true);
    assert.equal(state.hasUnpricedMaterial({
      type: '赠品出库',
      materials: [{price: 0, quantity: 10}],
    }), false);
    assert.equal(state.hasUnpricedMaterial({
      type: '销售出库',
      materials: [{price: 8.5, quantity: 2}],
    }), false);

    const signedOrder = {id: '1', code: 'D-20261223-001', customer_id: 'cust-1', status: '已签收', type: '销售出库', materials: []};
    state.openRevise(signedOrder);
    assert.equal(state.visible, true);
    assert.equal(state.action, 'revise');
    assert.match(state.title, /D-20261223-001/);

    state.openFinanceApprove(signedOrder);
    assert.equal(state.action, 'finance_approve');
    assert.match(state.title, /D-20261223-001/);
  } finally {
    instance.unmount();
  }
});

test('inbound/receipt/index.vue: defaults to all tab and switches queues cleanly', async () => {
  const requests = [];
  const instance = mountSfc('../src/views/inbound/receipt/index.vue', {
    '@/enums/inbound.ts': inboundEnums,
    '@/store/modules/auth.ts': {useAuthStore: () => ({authButtonListGet: [{perms: 'inbound:receipt:list'}, {perms: 'inbound:price:view'}]})},
    '@/api/inbound': {
      reqInboundReceipts: async (params) => {
        requests.push({...params});
        return {code: 200, msg: '成功', data: {list: [], total: 0}};
      },
    },
    'element-plus': {ElMessage: {error() {}, warning() {}}},
    'number-precision': {__esModule: true, default: NP},
    '@/utils/time.ts': timeUtils,
    '@/utils/rmb.ts': rmbUtils,
  });

  try {
    await settle();
    assert.equal(instance.state.activeTab, 'all');
    const listRequests = () => requests.filter((r) => r.size !== 5);
    assert.equal(listRequests().length, 1);
    assert.equal(listRequests()[0].finance_status, '');
    assert.equal(listRequests()[0].pending_finance, 0);

    await instance.state.switchTab('pending_finance');
    assert.equal(listRequests().at(-1).finance_status, 'pending_review');
    assert.equal(listRequests().at(-1).pending_finance, 1);

    await instance.state.switchTab('approved');
    assert.equal(listRequests().at(-1).finance_status, 'approved');
    assert.equal(listRequests().at(-1).pending_finance, 0);
  } finally {
    instance.unmount();
  }
});

test('Revise.vue: sorts latest prices first, auto-fills only unpriced lines preferring formal quotes, and submits', async () => {
  const toasts = [];
  const submitted = [];
  let succeeded = false;

  const priceBook = {
    'mat-quoted': [
      {price: 9.5, since: 100, customer_id: 'cust-1', customer_name: '客户甲', source_type: 'outbound', source_valid: true},
      {price: 12.8, since: 200, customer_id: 'cust-1', customer_name: '客户甲', source_type: 'material_quote', source_valid: true},
      {price: 15.0, since: 300, customer_id: 'cust-1', customer_name: '客户甲', source_type: 'outbound', source_valid: true},
      {price: 99.0, since: 400, customer_id: 'cust-1', customer_name: '客户甲', source_type: 'material_quote', source_valid: false},
    ],
    'mat-history-only': [
      {price: 6.2, since: 120, customer_id: 'cust-1', customer_name: '客户甲', source_type: 'outbound', source_valid: true},
      {price: 7.4, since: 260, customer_id: 'cust-1', customer_name: '客户甲', source_type: 'outbound', source_valid: true},
    ],
    'mat-missing': [],
  };

  const dialog = mountSfc('../src/views/outbound/receipt/components/Revise.vue', {
    '@/api/outbound': {
      reqOutboundOrderMaterials: async () => ({
        code: 200,
        msg: '成功',
        data: [
          {id: '1', index: 1, material_id: 'mat-priced', name: '螺栓A', model: 'M6', specification: '', price: 5, quantity: 2, unit: '件', weight: 0, returned_quantity: 0},
          {id: '2', index: 2, material_id: 'mat-quoted', name: '螺栓B', model: 'M8', specification: '', price: 0, quantity: 10, unit: '件', weight: 0, returned_quantity: 0},
          {id: '3', index: 3, material_id: 'mat-history-only', name: '螺栓C', model: 'M10', specification: '', price: 0, quantity: 5, unit: '件', weight: 0, returned_quantity: 0},
          {id: '4', index: 4, material_id: 'mat-missing', name: '螺栓D', model: 'M12', specification: '', price: 0, quantity: 3, unit: '件', weight: 0, returned_quantity: 0},
        ],
      }),
      reqReviseOutboundOrder: async (payload) => {
        submitted.push(payload);
        return {code: 200, msg: '成功'};
      },
    },
    '@/api/material': {
      reqMaterialPrices: async (materialId) => ({code: 200, msg: '成功', data: priceBook[materialId] ?? []}),
      reqRemoveMaterialPrice: async () => ({code: 200, msg: '成功'}),
    },
    'element-plus': {
      ElMessage: {
        success: (msg) => toasts.push(['success', msg]),
        warning: (msg) => toasts.push(['warning', msg]),
        info: (msg) => toasts.push(['info', msg]),
        error: (msg) => toasts.push(['error', msg]),
      },
    },
    'number-precision': {__esModule: true, default: NP},
    '@/utils/time.ts': {DateFormat: () => '2026-11-20'},
    '@/utils/name_encrypt.ts': {nameEncrypt: (v) => v},
  }, {
    code: 'O-20261120-009',
    customer_id: 'cust-1',
    onSuccess: () => { succeeded = true; },
  });

  try {
    await settle();
    const {state} = dialog;
    assert.equal(state.initialTotalAmount, 10);
    assert.equal(state.total_amount, 10);
    assert.equal(state.unpricedCount, 3);

    // Hover price list sorts valid records newest-first and drops source_valid=false
    await state.getPrices('mat-quoted');
    assert.deepEqual(state.prices.map((p) => p.price), [15.0, 12.8, 9.5]);

    // Auto-fill updates only unpriced rows, prefers formal quote (12.8) for mat-quoted,
    // falls back to latest valid price (7.4) for mat-history-only, leaves mat-priced (5) & mat-missing (0)
    await state.applyLatestQuotes();
    assert.deepEqual(
      state.materials.map((m) => [m.material_id, m.price]),
      [
        ['mat-priced', 5],
        ['mat-quoted', 12.8],
        ['mat-history-only', 7.4],
        ['mat-missing', 0],
      ],
    );
    // 5*2 + 12.8*10 + 7.4*5 = 10 + 128 + 37 = 175
    assert.equal(state.total_amount, 175);
    assert.equal(state.unpricedCount, 1);
    assert.equal(toasts.at(-1)[0], 'warning');
    assert.match(toasts.at(-1)[1], /M12/);

    // Manually fill the last missing price and submit
    state.materials[3].price = 20;
    state.computeTotalAmount();
    assert.equal(state.total_amount, 235);
    assert.equal(state.unpricedCount, 0);

    await state.submit();
    assert.equal(succeeded, true);
    assert.equal(submitted.length, 1);
    assert.deepEqual(submitted[0], {
      code: 'O-20261120-009',
      customer_id: 'cust-1',
      materials_price: [
        {material_id: 'mat-priced', price: 5, tax_mode: 'tax_included'},
        {material_id: 'mat-quoted', price: 12.8, tax_mode: 'tax_included'},
        {material_id: 'mat-history-only', price: 7.4, tax_mode: 'tax_included'},
        {material_id: 'mat-missing', price: 20, tax_mode: 'tax_included'},
      ],
    });
  } finally {
    dialog.unmount();
  }
});

test('material/quote/index.vue: split date pickers compute Beijing full-day Unix timestamps and validate range', async () => {
  const queryCalls = [];
  const warnings = [];
  const page = mountSfc('../src/views/material/quote/index.vue', {
    '@/api/customer': {
      reqCustomerList: async () => ({code: 200, msg: '成功', data: {list: [{id: 'cust-1', name: '测试客户'}]}}),
    },
    '@/api/material': {
      reqNewCustomerMaterials: async (params) => {
        queryCalls.push({...params});
        return {code: 200, msg: '成功', data: {list: [], total: 0}};
      },
      reqExportNewCustomerMaterialQuotes: async () => new Blob([]),
      reqLatestMaterialDeliveryRebuildTask: async () => ({code: 200, msg: '成功', data: null}),
      reqRebuildNewCustomerMaterials: async () => ({code: 200, msg: '成功', data: null}),
    },
    '@/utils/time.ts': timeUtils,
    'element-plus': {
      ElMessage: {
        warning: (msg) => warnings.push(msg),
        error: () => {},
        success: () => {},
      },
      ElMessageBox: {confirm: async () => 'cancel'},
    },
  });

  try {
    await settle();
    const {state} = page;
    assert.match(state.startDate, /^\d{4}-\d{2}-\d{2}$/);
    assert.match(state.endDate, /^\d{4}-\d{2}-\d{2}$/);

    state.searchForm.customer_id = 'cust-1';
    state.startDate = '2026-12-01';
    state.endDate = '2026-12-23';
    await state.getDeliveries();
    assert.equal(queryCalls.length, 1);
    assert.equal(queryCalls[0].start_time, timeUtils.parseBeijingDateStartUnix('2026-12-01'));
    assert.equal(queryCalls[0].end_time, timeUtils.parseBeijingDateEndUnix('2026-12-23'));
    assert.equal(queryCalls[0].end_time - queryCalls[0].start_time, 23 * 86400 - 1);

    // 同一天选择也应覆盖全天 00:00:00 ~ 23:59:59
    state.startDate = '2026-12-23';
    state.endDate = '2026-12-23';
    const exportPayload = state.buildExportPayload();
    assert.equal(exportPayload.start_time, timeUtils.parseBeijingDateStartUnix('2026-12-23'));
    assert.equal(exportPayload.end_time, timeUtils.parseBeijingDateEndUnix('2026-12-23'));
    assert.equal(exportPayload.end_time - exportPayload.start_time, 86399);

    // 缺少开始/结束日期或开始晚于结束应拦截
    state.startDate = '';
    await state.getDeliveries();
    assert.equal(queryCalls.length, 1);
    assert.match(warnings.at(-1), /开始日期/);

    state.startDate = '2026-12-24';
    state.endDate = '2026-12-23';
    await state.getDeliveries();
    assert.equal(queryCalls.length, 1);
    assert.match(warnings.at(-1), /不能晚于/);
    assert.equal(state.buildExportPayload(), null);

    state.resetSearch();
    assert.match(state.startDate, /^\d{4}-\d{2}-\d{2}$/);
    assert.match(state.endDate, /^\d{4}-\d{2}-\d{2}$/);
  } finally {
    page.unmount();
  }
});
