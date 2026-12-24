<script setup lang="ts">
/*修改出库单物料单价*/

import {computed, onMounted, ref} from "vue";
import {OutboundOrderMaterial, OutboundOrderMaterialRevise} from "@/api/outbound/types.ts";
import {reqOutboundOrderMaterials, reqReviseOutboundOrder} from "@/api/outbound";
import {ElMessage, ElMessageBox} from "element-plus";
import {MaterialPrice} from "@/api/material/types.ts";
import {reqMaterialPrices, reqRemoveMaterialPrice} from "@/api/material";
import NP from "number-precision";
import {DateFormat} from "@/utils/time.ts";
import {nameEncrypt} from "@/utils/name_encrypt.ts";

const formatDecimal3 = (value: number | undefined): string => {
  const num = Number(value ?? 0);
  if (!Number.isFinite(num)) return "0.000";
  const rounded = NP.round(num, 3);
  return (Object.is(rounded, -0) ? 0 : rounded).toFixed(3);
};

defineOptions({
  name: 'Revise'
})

const props = withDefaults(defineProps<{
  code?: string;
  customer_id?: string;
}>(), {
  code: '',
  customer_id: '',
})
const emit = defineEmits(['success', 'cancel'])
const loading = ref<boolean>(false)
const autoFilling = ref<boolean>(false)

const materials = ref<OutboundOrderMaterial[]>([])
const initialTotalAmount = ref<number>(0)
const total_amount = ref<number>(0)

const sumMaterialsAmount = (rows: OutboundOrderMaterial[]) => {
  return rows.reduce((sum, current) => {
    return NP.plus(sum, NP.times(Number(current.price ?? 0), current.quantity))
  }, 0)
}

//计算总金额
const computeTotalAmount = () => {
  total_amount.value = sumMaterialsAmount(materials.value)
}

const unpricedCount = computed(() => {
  return materials.value.filter((item) => Number(item.price ?? 0) <= 0).length
})

const sortPricesForDisplay = (list: MaterialPrice[] = []) => {
  return [...list]
    .filter((item) => item.source_valid !== false)
    .sort((a, b) => {
      if (b.since !== a.since) {
        return b.since - a.since
      }
      if (a.source_type === 'material_quote' && b.source_type !== 'material_quote') {
        return -1
      }
      if (b.source_type === 'material_quote' && a.source_type !== 'material_quote') {
        return 1
      }
      return 0
    })
}

const pickBestQuotePrice = (list: MaterialPrice[] = []): MaterialPrice | undefined => {
  const validPositive = list.filter((item) => item.source_valid !== false && item.price > 0)
  const quotePrices = validPositive
    .filter((item) => item.source_type === 'material_quote')
    .sort((a, b) => b.since - a.since)
  if (quotePrices.length > 0) {
    return quotePrices[0]
  }
  return validPositive.sort((a, b) => b.since - a.since)[0]
}

//查询出库单物料列表
const getOrderMaterials = async (order_code: string) => {
  const res = await reqOutboundOrderMaterials({order_code})
  if (res.code === 200) {
    materials.value = res.data ?? []
    initialTotalAmount.value = sumMaterialsAmount(materials.value)
    computeTotalAmount()
  } else {
    ElMessage.error(res.msg)
  }
}

//查询物料价格列表
const prices = ref<MaterialPrice[]>([])
const getPrices = async (material_id: string) => {
  if (!props.customer_id) {
    ElMessage.warning('请选择客户')
    return
  }

  prices.value = []
  const res = await reqMaterialPrices(material_id, props.customer_id)
  if (res.code === 200) {
    prices.value = sortPricesForDisplay(res.data ?? [])
  } else {
    ElMessage.error(res.msg)
  }
}

//一键带入未定价物料的最新报价
const applyLatestQuotes = async () => {
  if (!props.customer_id) {
    ElMessage.warning('当前单据未关联客户，无法匹配客户报价')
    return
  }
  const unpricedRows = materials.value.filter((item) => Number(item.price ?? 0) <= 0)
  if (unpricedRows.length === 0) {
    ElMessage.info('当前单据没有未定价物料')
    return
  }

  autoFilling.value = true
  try {
    const uniqueMaterialIds = Array.from(new Set(unpricedRows.map((item) => item.material_id)))
    const priceMap = new Map<string, number>()

    await Promise.all(
      uniqueMaterialIds.map(async (materialId) => {
        const res = await reqMaterialPrices(materialId, props.customer_id)
        if (res.code === 200) {
          const best = pickBestQuotePrice(res.data ?? [])
          if (best) {
            priceMap.set(materialId, best.price)
          }
        }
      }),
    )

    let filledCount = 0
    const missingLabels: string[] = []
    for (const row of unpricedRows) {
      const matchedPrice = priceMap.get(row.material_id)
      if (matchedPrice !== undefined && matchedPrice > 0) {
        row.price = matchedPrice
        filledCount++
      } else {
        missingLabels.push(row.model || row.name)
      }
    }
    computeTotalAmount()

    if (filledCount > 0 && missingLabels.length === 0) {
      ElMessage.success(`已带入 ${filledCount} 项未定价物料的最新报价，请核对后点击确定`)
    } else if (filledCount > 0) {
      ElMessage.warning(`已带入 ${filledCount} 项报价；仍有 ${missingLabels.length} 项暂无有效报价：${missingLabels.join('、')}`)
    } else {
      ElMessage.warning('未查询到未定价物料的有效客户报价，请先完成报价转定价或手动输入')
    }
  } catch {
    ElMessage.error('获取客户最新报价失败，请重试')
  } finally {
    autoFilling.value = false
  }
}

//删除物料价格（二次确认）
const removeMaterialPrice = async (id: string, customer_id: string, price: number) => {
  try {
    await ElMessageBox.confirm(`确认永久删除该物料历史单价 ${price}？`, '删除价格确认', {
      type: 'warning',
      confirmButtonText: '确认删除',
      cancelButtonText: '取消',
    })
  } catch {
    return
  }
  const res = await reqRemoveMaterialPrice(id, customer_id, price)
  if (res.code === 200) {
    ElMessage.success(res.msg)
    await getPrices(id)
  } else {
    ElMessage.error(res.msg)
  }
}

//提交物料单价
const submit = async () => {
  const req: OutboundOrderMaterialRevise = {
    code: props.code,
    customer_id: props.customer_id,
    materials_price: materials.value.map((item) => ({
      material_id: item.material_id,
      price: Number(item.price ?? 0),
      tax_mode: item.tax_mode === 'tax_excluded' ? 'tax_excluded' : 'tax_included',
    })),
  }

  loading.value = true
  try {
    const res = await reqReviseOutboundOrder(req)
    if (res.code === 200) {
      ElMessage.success(res.msg || '修改成功')
      emit('success')
    } else {
      ElMessage.error(res.msg)
    }
  } finally {
    loading.value = false
  }
}

onMounted(async () => {
  await getOrderMaterials(props.code)
})
</script>

<template>
  <div>
    <div class="revise-toolbar">
      <div class="revise-summary">
        <el-tag v-if="unpricedCount > 0" type="danger">待补价物料：{{ unpricedCount }} 项</el-tag>
        <el-tag v-else type="success">全部物料已定价</el-tag>
        <span class="summary-text">原物料金额：<b>¥{{ formatDecimal3(initialTotalAmount) }}</b></span>
        <span class="summary-text">修改后物料金额：<b class="amount-highlight">¥{{ formatDecimal3(total_amount) }}</b></span>
      </div>
      <el-button
          type="primary"
          plain
          size="default"
          :loading="autoFilling"
          :disabled="loading || autoFilling || unpricedCount === 0 || !props.customer_id"
          @click="applyLatestQuotes"
      >
        一键带入最新报价
      </el-button>
    </div>

    <el-table
        border
        stripe
        :data="materials"
    >
      <template #empty>
        <el-empty/>
      </template>
      <el-table-column label="序号" prop="index" width="80px"/>
      <el-table-column label="物料名称" prop="name"/>
      <el-table-column label="物料型号" prop="model"/>
      <el-table-column label="规格" prop="specification"/>
      <el-table-column label="计划数量" prop="quantity" align="center" width="130px">
        <template #default="{row}">
          {{ row.quantity }}{{ row.unit }}
        </template>
      </el-table-column>

      <el-table-column label="单价" prop="price" width="240px">
        <template #default="{row}">
          <div class="price-input-cell">
            <el-popover
                placement="right"
                :title="`[${row.name}] 历史价格与报价：`"
                :width="360"
                trigger="hover"
                @before-enter="getPrices(row.material_id)"
            >
              <template #reference>
                <el-input-number
                    v-model="row.price"
                    :controls="false"
                    :precision="3"
                    :step="1"
                    :min="0"
                    :value-on-clear="0"
                    size="default"
                    autocomplete="off"
                    @change="computeTotalAmount"
                />
              </template>
              <div v-if="prices.length > 0" class="price-tags">
                <el-tag
                    v-for="(one, idx) in prices"
                    :key="idx"
                    class="price-tag"
                    size="default"
                    :type="one.source_type === 'material_quote' ? 'success' : 'primary'"
                    :closable="one.source_type !== 'material_quote'"
                    @click="() => { row.price = one.price; computeTotalAmount() }"
                    @close="removeMaterialPrice(row.material_id, props.customer_id, one.price)"
                >
                  {{ one.source_type === 'material_quote' ? '[报价定价] ' : '' }}{{ formatDecimal3(one.price) }}({{ nameEncrypt(one.customer_name) }})[{{ DateFormat(one.since) }}]
                </el-tag>
              </div>
              <el-text
                  v-else
                  size="small"
              >暂无
              </el-text>
            </el-popover>
            <el-tag
                v-if="(row.price ?? 0) <= 0"
                size="small"
                type="danger"
                effect="plain"
            >未定价</el-tag>
          </div>
        </template>
      </el-table-column>
      <el-table-column label="含税开票" width="100px" align="center">
        <template #default="{row}">
          <el-checkbox
            :model-value="row.tax_mode !== 'tax_excluded'"
            @update:model-value="(val: any) => { row.tax_mode = val ? 'tax_included' : 'tax_excluded' }"
          >含税</el-checkbox>
        </template>
      </el-table-column>
      <el-table-column label="金额" width="140px" align="right">
        <template #default="{row}">
          ¥{{ formatDecimal3(NP.times(Number(row.price ?? 0), row.quantity)) }}
        </template>
      </el-table-column>
    </el-table>
    <div class="revise-footer">
      <el-button size="default" @click="emit('cancel')">取消</el-button>
      <el-button size="default" plain type="primary" :loading="loading" :disabled="loading || autoFilling" @click="submit">确定</el-button>
    </div>
  </div>
</template>

<style scoped lang="scss">
.revise-toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 12px;
}

.revise-summary {
  display: flex;
  flex-wrap: wrap;
  gap: 16px;
  align-items: center;
}

.summary-text {
  font-size: 14px;
  color: var(--el-text-color-regular);
}

.amount-highlight {
  color: var(--el-color-primary);
}

.price-input-cell {
  display: flex;
  gap: 8px;
  align-items: center;
}

.price-tags {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.price-tag {
  cursor: pointer;
}

.revise-footer {
  display: flex;
  gap: 8px;
  justify-content: flex-end;
  margin-top: 16px;
}
</style>
