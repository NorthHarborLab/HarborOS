<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Check, Copy } from "lucide-vue-next";
import { ref, watch } from "vue";

const props = defineProps<{ open: boolean; password: string }>();
const emit = defineEmits<{ close: [] }>();
const copied = ref(false);
watch(
  () => props.open,
  () => (copied.value = false),
);
async function copy(): Promise<void> {
  await navigator.clipboard.writeText(props.password);
  copied.value = true;
}
</script>

<template>
  <FormModal
    :open="open"
    title="一次性临时密码"
    confirm-text="我已安全保存"
    :show-reset="false"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <div class="temporary-password">
      <p>
        该临时密码已同步写入宿主机 Linux
        系统账号，只显示一次。关闭后无法再次查看，请通过安全渠道交给用户。
      </p>
      <div class="password-value">
        <code>{{ password }}</code
        ><button type="button" class="button secondary" @click="copy">
          <Check v-if="copied" :size="14" /><Copy v-else :size="14" />{{
            copied ? "已复制" : "复制"
          }}
        </button>
      </div>
    </div>
  </FormModal>
</template>
