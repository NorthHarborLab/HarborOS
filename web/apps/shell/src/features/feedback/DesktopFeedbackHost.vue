<script setup lang="ts">
import { computed, nextTick, ref, watch } from "vue";
import {
  CircleCheck,
  CircleHelp,
  CircleX,
  Info,
  OctagonX,
  TriangleAlert,
  X,
} from "lucide-vue-next";
import { useDesktopFeedbackStore } from "./store";

const feedback = useDesktopFeedbackStore();
const dialog = ref<HTMLDialogElement>();
const options = computed(() => feedback.current?.options);

watch(
  () => feedback.current?.id,
  async (id) => {
    if (!id) {
      dialog.value?.close();
      return;
    }
    await nextTick();
    if (!dialog.value?.open) dialog.value?.showModal();
    await nextTick();
    const selected = dialog.value?.querySelector<HTMLButtonElement>(
      "[data-autofocus='true'], .message-button:last-of-type",
    );
    selected?.focus({ preventScroll: true });
  },
  { immediate: true },
);

const icon = (type?: string) => {
  if (type === "success") return CircleCheck;
  if (type === "warning") return TriangleAlert;
  if (type === "error") return CircleX;
  if (type === "failed") return OctagonX;
  if (type === "question") return CircleHelp;
  return Info;
};

const alertRole = (type?: string) => (type === "error" || type === "failed" ? "alert" : "status");
</script>

<template>
  <dialog
    v-if="options"
    :key="feedback.current?.id"
    ref="dialog"
    class="desktop-message-dialog"
    :class="options.type"
    :aria-labelledby="`desktop-message-title-${feedback.current?.id}`"
    @cancel.prevent="feedback.choose(null)"
  >
    <section>
      <header>
        <div class="message-heading">
          <span class="message-icon"><component :is="icon(options.type)" :size="22" /></span>
          <h2 :id="`desktop-message-title-${feedback.current?.id}`">{{ options.title }}</h2>
        </div>
        <button
          type="button"
          class="message-close"
          aria-label="关闭消息"
          @click="feedback.choose(null)"
        >
          <X :size="18" />
        </button>
      </header>
      <p>{{ options.content }}</p>
      <footer>
        <button
          v-for="item in options.buttons"
          :key="item.id"
          type="button"
          class="message-button"
          :class="item.variant ?? 'secondary'"
          :data-autofocus="item.autofocus || undefined"
          @click="feedback.choose(item.id)"
        >
          {{ item.label }}
        </button>
      </footer>
    </section>
  </dialog>

  <aside class="desktop-tip-stack" aria-live="polite" aria-atomic="false">
    <TransitionGroup name="desktop-tip">
      <article
        v-for="item in feedback.tips"
        :key="item.id"
        class="desktop-tip"
        :class="item.type"
        :role="alertRole(item.type)"
      >
        <span v-if="item.icon" class="tip-icon"
          ><component :is="icon(item.type)" :size="18"
        /></span>
        <span>{{ item.content }}</span>
        <button type="button" aria-label="关闭提示" @click="feedback.dismissTip(item.id)">
          <X :size="16" />
        </button>
      </article>
    </TransitionGroup>
  </aside>
</template>

<style scoped>
.desktop-message-dialog {
  width: min(460px, calc(100vw - 32px));
  padding: 0;
  color: var(--text);
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
}

.desktop-message-dialog::backdrop {
  background: var(--backdrop);
}

.desktop-message-dialog section {
  display: grid;
}

.desktop-message-dialog header,
.desktop-message-dialog footer {
  display: flex;
  align-items: center;
  padding: 14px 16px;
  background: var(--surface-muted);
}

.desktop-message-dialog header {
  justify-content: space-between;
  border-bottom: 1px solid var(--border);
}

.desktop-message-dialog footer {
  justify-content: flex-end;
  flex-wrap: wrap;
  gap: 8px;
  border-top: 1px solid var(--border);
}

.message-heading {
  min-width: 0;
  display: flex;
  align-items: center;
  gap: 10px;
}

.message-heading h2 {
  margin: 0;
  overflow: hidden;
  color: var(--text-strong);
  font-size: 15px;
  font-weight: 650;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.message-icon,
.tip-icon {
  flex: none;
  display: grid;
  place-items: center;
  color: var(--accent);
}

.success .message-icon,
.desktop-tip.success .tip-icon {
  color: var(--success);
}

.warning .message-icon,
.desktop-tip.warning .tip-icon {
  color: var(--warning);
}

.error .message-icon,
.failed .message-icon,
.desktop-tip.error .tip-icon,
.desktop-tip.failed .tip-icon {
  color: var(--danger);
}

.desktop-message-dialog > section > p {
  min-height: 76px;
  margin: 0;
  padding: 20px 20px 24px;
  overflow-wrap: anywhere;
  color: var(--text);
  font-size: 14px;
  line-height: 1.65;
  white-space: pre-wrap;
}

.message-close,
.desktop-tip button {
  flex: none;
  display: grid;
  place-items: center;
  padding: 4px;
  color: var(--text-muted);
  background: transparent;
  border: 0;
  border-radius: 4px;
  cursor: pointer;
}

.message-close:hover,
.desktop-tip button:hover {
  color: var(--text);
  background: var(--control-hover);
}

.message-button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  min-height: 32px;
  padding: 0 14px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  line-height: 1;
  text-align: center;
  vertical-align: middle;
  white-space: nowrap;
  cursor: pointer;
}
.message-button > svg {
  display: block;
  flex: none;
}

.message-button:hover {
  background: var(--control-hover);
}

.message-button.primary {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
.message-button.primary:disabled {
  color: var(--on-accent);
  opacity: 0.45;
  cursor: not-allowed;
}

.message-button.danger {
  color: var(--on-danger, #ffffff);
  background: var(--danger-solid, #c42b1c);
  border-color: var(--danger-solid, #c42b1c);
}

.desktop-tip-stack {
  position: fixed;
  top: 16px;
  right: 16px;
  z-index: 12000;
  width: min(400px, calc(100vw - 32px));
  display: grid;
  gap: 10px;
  pointer-events: none;
}

.desktop-tip {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: center;
  gap: 10px;
  padding: 11px 12px;
  color: var(--text);
  background: var(--surface-elevated);
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
  font-size: 13px;
  line-height: 1.5;
  pointer-events: auto;
}

.desktop-tip > span:nth-child(2) {
  min-width: 0;
  overflow-wrap: anywhere;
}

.desktop-tip-enter-active,
.desktop-tip-leave-active {
  transition:
    opacity var(--motion-normal, 160ms) var(--motion-ease-enter, cubic-bezier(0.1, 0.9, 0.2, 1)),
    transform var(--motion-normal, 160ms) var(--motion-ease-enter, cubic-bezier(0.1, 0.9, 0.2, 1));
}

.desktop-tip-enter-from,
.desktop-tip-leave-to {
  opacity: 0;
  transform: translateX(16px);
}

@media (prefers-reduced-motion: reduce) {
  .desktop-tip-enter-active,
  .desktop-tip-leave-active {
    transition: none;
  }
}
</style>
