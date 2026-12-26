<script setup lang="ts">
import { nextTick, ref, useId, watch } from "vue";
import { X } from "lucide-vue-next";

const props = withDefaults(
  defineProps<{
    open: boolean;
    title: string;
    busy?: boolean;
    confirmDisabled?: boolean;
    confirmText?: string;
    cancelText?: string;
    showReset?: boolean;
    resetText?: string;
    busyText?: string;
  }>(),
  {
    busy: false,
    confirmDisabled: false,
    confirmText: "保存",
    cancelText: "取消",
    showReset: true,
    resetText: "重置",
    busyText: "处理中…",
  },
);

const emit = defineEmits<{
  cancel: [];
  confirm: [];
  reset: [];
}>();

const dialog = ref<HTMLDialogElement>();
const titleId = useId();

watch(
  () => props.open,
  async (open) => {
    await nextTick();
    const el = dialog.value;
    if (!el) return;
    if (open) {
      if (!el.open) el.showModal();
    } else if (el.open) {
      el.close();
    }
  },
  { immediate: true },
);

function onCancel(event?: Event) {
  event?.preventDefault();
  if (!props.busy) emit("cancel");
}

function onSubmit() {
  if (!props.busy && !props.confirmDisabled) emit("confirm");
}
</script>

<template>
  <dialog ref="dialog" class="store-modal" :aria-labelledby="titleId" @cancel="onCancel">
    <form class="store-modal-form" @submit.prevent="onSubmit">
      <header class="store-modal-header">
        <h2 :id="titleId">{{ title }}</h2>
        <button
          type="button"
          class="store-icon-button"
          :disabled="busy"
          :aria-label="cancelText"
          @click="onCancel()"
        >
          <X :size="15" />
        </button>
      </header>
      <div class="store-modal-body">
        <slot />
      </div>
      <footer class="store-modal-footer">
        <button
          v-if="showReset"
          type="button"
          class="button"
          :disabled="busy"
          @click="emit('reset')"
        >
          {{ resetText }}
        </button>
        <span class="store-modal-spacer" />
        <button type="button" class="button" :disabled="busy" @click="onCancel()">
          {{ cancelText }}
        </button>
        <button type="submit" class="button primary" :disabled="busy || confirmDisabled">
          {{ busy ? busyText : confirmText }}
        </button>
      </footer>
    </form>
  </dialog>
</template>

<style scoped>
.store-modal {
  box-sizing: border-box;
  width: min(560px, calc(100vw - 32px));
  max-height: calc(100vh - 32px);
  padding: 0;
  border: 1px solid var(--border-strong);
  border-radius: 10px;
  background: var(--surface-elevated);
  color: var(--text);
  box-shadow: var(--shadow-elevated);
}
.store-modal::backdrop {
  background: var(--backdrop);
}
.store-modal-form {
  display: flex;
  flex-direction: column;
  max-height: calc(100vh - 32px);
}
.store-modal-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 12px 16px;
  border-bottom: 1px solid var(--border);
  background: var(--surface-muted);
}
.store-modal-header h2 {
  margin: 0;
  font-size: 15px;
  font-weight: 600;
  color: var(--text-strong);
}
.store-icon-button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 28px;
  height: 28px;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.store-icon-button:hover:not(:disabled) {
  background: var(--control-hover);
  color: var(--text-strong);
}
.store-modal-body {
  flex: 1;
  overflow: auto;
  padding: 16px;
  background: var(--surface);
}
.store-modal-footer {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 12px 16px;
  border-top: 1px solid var(--border);
  background: var(--surface-muted);
}
.store-modal-spacer {
  flex: 1;
}
</style>
