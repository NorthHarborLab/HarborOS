<script setup lang="ts">
import { copyTextToClipboard, createTranslator } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Check, Copy } from "lucide-vue-next";
import { ref, watch } from "vue";

const props = defineProps<{ open: boolean; password: string }>();
const emit = defineEmits<{ close: [] }>();
const t = createTranslator({
  title: { "zh-CN": "一次性临时密码", "en-US": "One-time temporary password" },
  saved: { "zh-CN": "我已安全保存", "en-US": "I have saved it securely" },
  hint: {
    "zh-CN":
      "该临时密码已同步写入宿主机 Linux 系统账号，只显示一次。关闭后无法再次查看，请通过安全渠道交给用户。",
    "en-US":
      "This password has been applied to the host Linux account. It is shown only once. Share it with the user through a secure channel before closing.",
  },
  copy: { "zh-CN": "复制", "en-US": "Copy" },
  copied: { "zh-CN": "已复制", "en-US": "Copied" },
  manual: { "zh-CN": "请手动复制", "en-US": "Copy manually" },
});
const displayed = ref<HTMLElement>();
const copied = ref(false);
const failed = ref(false);
watch([() => props.open, () => props.password], () => {
  copied.value = failed.value = false;
});
async function copy(): Promise<void> {
  const value = props.password;
  const ok = await copyTextToClipboard(value);
  if (props.open && value === props.password) {
    copied.value = ok;
    failed.value = !ok;
    // 原生模态框外的临时文本框可能无法获得焦点, 直接选中当前弹窗内的值
    if (!ok && displayed.value) {
      displayed.value.focus();
      window.getSelection()?.selectAllChildren(displayed.value);
    }
  }
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('title')"
    :confirm-text="t('saved')"
    :show-reset="false"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <div class="temporary-password">
      <p>{{ t("hint") }}</p>
      <div class="password-value">
        <code ref="displayed" tabindex="0">{{ password }}</code
        ><button type="button" class="button secondary" aria-live="polite" @click="copy">
          <Check v-if="copied" :size="14" /><Copy v-else :size="14" />{{
            t(copied ? "copied" : failed ? "manual" : "copy")
          }}
        </button>
      </div>
    </div>
  </FormModal>
</template>
