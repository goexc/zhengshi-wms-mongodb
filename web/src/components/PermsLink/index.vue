
<script setup lang="ts">
import { computed, PropType } from "vue";
import { Types } from "@/utils/enum";
import { useAuthStore } from "@/store/modules/auth.ts";

const authStore = useAuthStore();

const props = defineProps({
  type: {//按钮类型
    type: String as PropType<Types>,
    default: Types.primary,
  },
  loading: {  // 按钮加载标识
    type: Boolean,
    default: false
  },
  disabled: {  // 按钮是否禁用
    type: Boolean,
    default: false
  },
  perms: {  // 按钮权限标识，外部使用者传入
    type: String,
    default: null
  },
  text: {
    type: String,
    default: ''
  }
})

const emit = defineEmits(['action'])
const handleClick = () => {
  emit('action')
}

const matchedButton = computed(() => {
  if (!props.perms) return null
  const matches = authStore.authButtonListGet.filter((b) => b.perms === props.perms)
  return matches.length > 0 ? matches[matches.length - 1] : null
})

const hasPerms = computed(() => matchedButton.value !== null)
const resolvedIcon = computed(() => matchedButton.value?.icon || '')
const resolvedLabel = computed(() => (props.text.length > 0 ? props.text : matchedButton.value?.name || ''))
</script>

<template>
  <!-- 带权限链接按钮 -->
  <el-link
      v-if="hasPerms"
      :type="type"
      :disabled="disabled || loading"
      :icon="resolvedIcon"
      class="link"
      @click="handleClick">
    {{ resolvedLabel }}
  </el-link>
</template>

<style scoped lang="scss">
.link{
  padding-right: 10px;
}
</style>