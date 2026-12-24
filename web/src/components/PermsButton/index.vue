<script setup lang="ts">
import { computed, type PropType } from "vue";
import { Sizes, Types } from "@/utils/enum";
import { useAuthStore } from "@/store/modules/auth.ts";

const authStore = useAuthStore();

const props = defineProps({
  type: {
    type: String as PropType<Types>,
    default: Types.primary,
  },
  size: {
    type: String as PropType<Sizes>,
    default: "default",
  },
  plain: {
    type: Boolean,
    default: false,
  },
  link: {
    type: Boolean,
    default: false,
  },
  circle: {
    type: Boolean,
    default: false,
  },
  loading: {
    type: Boolean,
    default: false,
  },
  disabled: {
    type: Boolean,
    default: false,
  },
  icon: {
    type: String,
    default: "",
  },
  perms: {
    type: String,
    default: null,
  },
  text: {
    type: String,
    default: "",
  },
});

const emit = defineEmits(["action"]);
const handleClick = () => {
  emit("action");
};

const matchedButton = computed(() => {
  if (!props.perms) return null;
  const matches = authStore.authButtonListGet.filter((b) => b.perms === props.perms);
  return matches.length > 0 ? matches[matches.length - 1] : null;
});

const hasPerms = computed(() => matchedButton.value !== null);
const resolvedIcon = computed(() =>
  props.icon.length > 0 ? props.icon : props.link ? "" : matchedButton.value?.icon || "",
);
const resolvedLabel = computed(() =>
  props.text.length > 0 ? props.text : matchedButton.value?.name || "",
);
</script>

<template>
  <!-- 带权限按钮（支持普通按钮、朴素按钮及表内轻量 link 模式） -->
  <el-button
    v-if="hasPerms"
    :size="size"
    :type="type"
    :plain="plain && !link"
    :link="link"
    :circle="circle"
    :loading="loading"
    :disabled="disabled"
    :icon="resolvedIcon"
    @click="handleClick"
  >
    <template v-if="!circle" #default>
      {{ resolvedLabel }}
    </template>
  </el-button>
</template>

<style scoped lang="scss"></style>
