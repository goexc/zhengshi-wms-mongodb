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

const rmbUtils = loadTypeScript('../src/utils/rmb.ts', {'number-precision': {__esModule: true, default: NP}});

test('index2.vue: tab switching, price_status filter, and reset work with 2-state workflow', async () => {
  const requests = [];
  const instance = mountSfc('../src/views/outbound/receipt/index2.vue', {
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
    'element-plus': {ElMessage: {error() {}}},
    'number-precision': {__esModule: true, default: NP},
    '@/utils/time.ts': {DateFormat: () => '', TimeFormat: () => ''},
    '@/utils/rmb.ts': rmbUtils,
  });

  try {
    await settle();
    assert.equal(requests.length, 1);
    assert.equal(requests[0].status, '已出库');
    assert.equal(requests[0].page, 1);

    await instance.state.switchTab('pending_finance');
    assert.equal(requests.at(-1).status, '已签收');
    assert.equal(requests.at(-1).pending_finance, 1);

    instance.state.form.page = 3;
    instance.state.form.price_status = 'has_unpriced';
    await instance.state.handleSearch();
    assert.equal(requests.at(-1).price_status, 'has_unpriced');
    assert.equal(requests.at(-1).page, 1);

    await instance.state.switchTab('signed');
    assert.equal(requests.at(-1).status, '已签收');
    assert.equal(requests.at(-1).pending_finance, 0);

    await instance.state.reset();
    assert.equal(requests.at(-1).price_status, '');
    assert.equal(requests.at(-1).status, '已签收');
  } finally {
    instance.unmount();
  }
});

test('index2.vue: unpriced tag applies only to receivable types and finance/revise dialogs open cleanly', async () => {
  const instance = mountSfc('../src/views/outbound/receipt/index2.vue', {
    '@/enums/outbound.ts': outboundEnums,
    '@/utils/enum.ts': {Sizes: {}, Types: {}},
    '@/store/modules/auth.ts': {useAuthStore: () => ({authButtonListGet: [{perms: 'outbound:price:view'}]})},
    '@/api/outbound': {
      reqOutboundOrders2: async () => ({code: 200, msg: '成功', data: {list: [], total: 0}}),
      reqOutboundOrders: async () => ({code: 200, msg: '成功', data: {list: [], total: 0}}),
    },
    'element-plus': {ElMessage: {error() {}}},
    'number-precision': {__esModule: true, default: NP},
    '@/utils/time.ts': {DateFormat: () => '', TimeFormat: () => ''},
    '@/utils/rmb.ts': rmbUtils,
  });

  try {
    await settle();
    const {state} = instance;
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
