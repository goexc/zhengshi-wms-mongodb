<script setup lang="ts">
import {computed, PropType} from "vue";
import {Sizes, Types} from "@/utils/enum";
import {useAuthStore} from "@/store/modules/auth.ts";

const authStore = useAuthStore()

const props = defineProps({
  type: {//按钮类型
    type: String as PropType<Types>,
    default: Types.primary,
  },
  size: {//按钮尺寸
    type: String as PropType<Sizes>,
    default: 'default',
  },
  plain: {  // 是否为朴素按钮
    type: Boolean,
    default: false
  },
  circle: {  // 是否为圆形按钮
    type: Boolean,
    default: false
  },
  loading: {  // 按钮加载标识
    type: Boolean,
    default: false
  },
  disabled: {  // 按钮是否禁用
    type: Boolean,
    default: false
  },
  icon: {//按钮图标
    type: String,
    default: ''
  },
  perms: {  // 按钮权限标识，外部使用者传入
    type: String,
    default: null
  },
  text: {//按钮文本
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
const resolvedIcon = computed(() => (props.icon.length > 0 ? props.icon : matchedButton.value?.icon || ''))
const resolvedLabel = computed(() => (props.text.length > 0 ? props.text : matchedButton.value?.name || ''))
</script>

<template>
  <!-- 带权限按钮 -->
  <el-button
      v-if="hasPerms"
      :size="size"
      :type="type"
      :plain="plain"
      :circle="circle"
      :loading="loading"
      :disabled="disabled"
      :icon="resolvedIcon"
      @click="handleClick">
    <template #default v-if="!circle">
      {{ resolvedLabel }}
    </template>
  </el-button>
</template>

<style scoped lang="scss">
</style>
