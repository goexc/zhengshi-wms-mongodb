<script setup lang="ts">
import { ref } from 'vue';
import { ElMessage } from 'element-plus';
import { reqLockOutboundOrders } from '@/api/outbound';
import { reqLockInboundReceipts } from '@/api/inbound';

defineOptions({ name: 'DocumentLockDialog' });

const props = defineProps<{
  docType: 'outbound' | 'inbound';
  ids: string[];
  codes: string[];
  mode: 'lock' | 'unlock';
}>();
const emit = defineEmits<{ success: []; cancel: [] }>();

const flags = ref<('reconciled' | 'invoiced' | 'paid')[]>(['reconciled']);
const remark = ref('');
const saving = ref(false);

async function submit() {
  if (props.mode === 'lock' && flags.value.length === 0) {
    ElMessage.warning('请至少选择一项锁定状态');
    return;
  }
  if (props.mode === 'unlock' && !remark.value.trim()) {
    ElMessage.warning('解锁必须填写原因');
    return;
  }
  saving.value = true;
  try {
    const payload = {
      ids: props.ids,
      action: props.mode,
      flags: props.mode === 'lock' ? flags.value : [],
      remark: remark.value.trim(),
    };
    const res = props.docType === 'outbound' ? await reqLockOutboundOrders(payload) : await reqLockInboundReceipts(payload);
    if (res.code !== 200) {
      ElMessage.error(res.msg);
      return;
    }
    ElMessage.success(props.mode === 'lock' ? '已锁定' : '已解锁');
    emit('success');
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <div>
    <el-alert
      :title="`本次${mode === 'lock' ? '锁定' : '解锁'} ${codes.length} 张单据：${codes.slice(0, 5).join('、')}${codes.length > 5 ? ' 等' : ''}`"
      :type="mode === 'lock' ? 'info' : 'warning'"
      :closable="false"
      class="mb-3"
    />
    <el-form label-width="100px">
      <el-form-item v-if="mode === 'lock'" label="锁定标记">
        <el-checkbox-group v-model="flags">
          <el-checkbox value="reconciled">已对账</el-checkbox>
          <el-checkbox value="invoiced">已开票</el-checkbox>
          <el-checkbox value="paid">已回款</el-checkbox>
        </el-checkbox-group>
      </el-form-item>
      <el-form-item :label="mode === 'lock' ? '锁定备注' : '解锁原因'" :required="mode === 'unlock'">
        <el-input v-model="remark" type="textarea" :rows="3" maxlength="200" :placeholder="mode === 'unlock' ? '请填写授权解锁原因（将写入审计日志）' : '可选'" />
      </el-form-item>
    </el-form>
    <div class="flex justify-end gap-2">
      <el-button @click="emit('cancel')">取消</el-button>
      <el-button :type="mode === 'lock' ? 'primary' : 'warning'" :loading="saving" @click="submit">
        {{ mode === 'lock' ? '确认锁定' : '确认解锁' }}
      </el-button>
    </div>
  </div>
</template>
