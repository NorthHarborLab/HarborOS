<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, useId, watch } from "vue";
import WindowControls from "./WindowControls.vue";
import { useMotion } from "./useMotion";
import { bindFormLayout } from "./formLayout";
import { formatDesktopDateTime } from "./dateTime";
import "./formLayout.css";
const motion = useMotion();
const props = withDefaults(
  defineProps<{
    open: boolean;
    title: string;
    busy?: boolean;
    confirmDisabled?: boolean;
    confirmText?: string;
    showReset?: boolean;
    maximizable?: boolean;
    initialFocus?: "field" | "cancel";
    busyText?: string;
    draftDirty?: boolean;
    draftRecoverable?: boolean;
    draftRecoveryAt?: string;
    draftError?: string;
  }>(),
  {
    confirmText: "保存",
    showReset: true,
    maximizable: true,
    initialFocus: "field",
    busyText: "处理中…",
  },
);
const emit = defineEmits<{
  cancel: [];
  confirm: [];
  reset: [];
  "restore-draft": [];
  "discard-draft": [];
}>();
const dialog = ref<HTMLDialogElement>();
const body = ref<HTMLElement>();
let layout: ReturnType<typeof bindFormLayout> | undefined;
onMounted(() => {
  if (body.value) layout = bindFormLayout(body.value);
});
onBeforeUnmount(() => layout?.dispose());
const cancelButton = ref<HTMLButtonElement>();
const titleId = useId();
const maximized = ref(false);
const recoveryTime = computed(() =>
  props.draftRecoveryAt
    ? formatDesktopDateTime(props.draftRecoveryAt, { includeZoneLabel: false })
    : "",
);
watch(
  () => props.open,
  async (open) => {
    await nextTick();
    if (props.open !== open || !dialog.value) return;
    if (open) {
      maximized.value = false;
      if (!dialog.value.open) dialog.value.showModal();
      layout?.refresh();
      const skipFocus =
        window !== window.top && navigator.userActivation && !navigator.userActivation.isActive;
      if (!skipFocus) {
        const field = Array.from(
          dialog.value.querySelectorAll<HTMLElement>(
            '[data-modal-title-field]:not(:disabled):not([readonly]), .modal-body input:not([type="hidden"]):not(:disabled):not([readonly]), .modal-body textarea:not(:disabled):not([readonly]), .modal-body select:not(:disabled), .modal-body [contenteditable="true"]',
          ),
        ).find((element) => element.getClientRects().length > 0);
        (props.initialFocus === "field"
          ? (field ?? cancelButton.value)
          : cancelButton.value
        )?.focus({
          preventScroll: true,
        });
      }
      motion.enter(dialog.value, undefined, "dialog");
    } else {
      motion.leave(
        dialog.value,
        () => {
          if (!props.open) dialog.value?.close();
        },
        "dialog",
      );
    }
  },
  { immediate: true },
);
function cancel(event?: Event) {
  event?.preventDefault();
  if (!props.busy) emit("cancel");
}
function submit() {
  if (!props.busy && !props.confirmDisabled) emit("confirm");
}
function titleDoubleClick(event: MouseEvent) {
  if (
    event.target instanceof Element &&
    event.target.closest("button, input, select, textarea, a, [contenteditable], [role=button]")
  )
    return;
  toggleMaximize();
}
function toggleMaximize() {
  if (props.maximizable) maximized.value = !maximized.value;
}
async function reset() {
  if (props.busy) return;
  emit("reset");
  await nextTick();
  layout?.refresh();
}
</script>
<template>
  <dialog
    ref="dialog"
    class="form-modal"
    :class="{ expanded: maximized }"
    :aria-labelledby="titleId"
    @cancel="cancel"
  >
    <form class="form-modal-form" @submit.prevent="submit">
      <header class="modal-title" @dblclick="titleDoubleClick">
        <div class="modal-title-content">
          <h2 :id="titleId">{{ title }}</h2>
          <slot name="title-extra" />
        </div>
        <WindowControls
          :maximized="maximized"
          :maximizable="maximizable"
          :busy="busy"
          @maximize="toggleMaximize"
          @close="cancel()"
        />
      </header>
      <div ref="body" class="modal-body">
        <div v-if="draftRecoveryAt" class="draft-recovery" role="status">
          <span>发现 {{ recoveryTime }} 保存的未提交草稿。</span>
          <button type="button" class="draft-action" @click="emit('restore-draft')">恢复</button>
          <button type="button" class="draft-action" @click="emit('discard-draft')">丢弃</button>
        </div>
        <p v-if="draftError" class="draft-error" role="alert">{{ draftError }}</p>
        <slot />
      </div>
      <footer class="modal-footer">
        <button
          v-if="showReset"
          type="button"
          class="button secondary"
          :disabled="busy"
          @click="reset"
        >
          重置</button
        ><span v-if="draftDirty" class="draft-state">未保存</span><span class="spacer" />
        <slot name="footer-actions" />
        <button
          ref="cancelButton"
          type="button"
          class="button secondary"
          :disabled="busy"
          @click="cancel()"
        >
          {{ draftRecoverable ? "取消（保留草稿）" : "取消" }}</button
        ><button type="submit" class="button primary" :disabled="busy || confirmDisabled">
          {{ busy ? busyText : confirmText }}
        </button>
      </footer>
    </form>
  </dialog>
</template>

<style scoped>
.form-modal {
  box-sizing: border-box;
  color: var(--text);
  background: var(--surface-elevated);
  border-color: var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
}
.form-modal::backdrop {
  background: var(--backdrop);
}
.modal-title,
.modal-footer {
  border-color: var(--border);
}
.modal-title {
  color: var(--text-strong);
  background: var(--surface-muted);
}
.modal-body {
  min-width: 0;
  background: var(--surface);
}
.modal-title-content {
  display: flex;
  align-items: center;
  gap: 18px;
  flex: 1;
  min-width: 0;
}
.modal-title-content h2 {
  flex: none;
}
.modal-body :deep(*) {
  box-sizing: border-box;
}
.modal-body :deep(input),
.modal-body :deep(select),
.modal-body :deep(textarea),
.modal-body :deep(.field) {
  min-width: 0;
  max-width: 100%;
}
.draft-recovery {
  display: flex;
  gap: 8px;
  align-items: center;
  padding: 8px 10px;
  margin-bottom: 10px;
  color: var(--text);
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 4px;
}
.draft-recovery span {
  flex: 1;
}
.draft-action {
  padding: 3px 8px;
  color: var(--accent);
  background: transparent;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}
.draft-error {
  margin: 0 0 10px;
  color: var(--danger);
}
.draft-state {
  color: var(--text-muted);
  font-size: 12px;
}
.modal-footer {
  background: var(--surface-muted);
}
.icon-button:hover:not(:disabled),
.button.secondary:hover:not(:disabled) {
  background: var(--control-hover);
}
.button.secondary {
  color: var(--text);
  background: var(--control);
  border-color: var(--border-strong);
}
.button.primary {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
</style>
