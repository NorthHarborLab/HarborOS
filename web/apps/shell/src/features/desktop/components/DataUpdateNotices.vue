<script setup lang="ts">
import { X } from "lucide-vue-next";
import { useDataUpdateStore } from "../dataUpdateStore";
import { useDesktopFeedbackStore } from "../../feedback/store";
const updates = useDataUpdateStore();
const feedback = useDesktopFeedbackStore();
async function reload(key: string) {
  try {
    await updates.request(key);
  } catch (error) {
    await feedback.tip({
      type: "error",
      content: error instanceof Error ? error.message : "重新加载失败，请重试",
    });
  }
}
</script>
<template>
  <aside class="data-update-notices" aria-label="数据更新提示" aria-live="polite">
    <section v-for="notice in updates.notices" :key="notice.key" class="data-update-notice">
      <button
        class="notice-close"
        type="button"
        aria-label="关闭更新提示"
        @click="updates.dismiss(notice.key)"
      >
        <X :size="16" />
      </button>
      <strong>{{ notice.title }}</strong>
      <p>数据已发生变化，是否重新加载？</p>
      <div>
        <button type="button" class="button secondary" @click="updates.dismiss(notice.key)">
          稍后
        </button>
        <button type="button" class="button primary" @click="reload(notice.key)">重新加载</button>
      </div>
    </section>
  </aside>
</template>
<style scoped>
.data-update-notices {
  position: fixed;
  right: 16px;
  bottom: 72px;
  z-index: 10040;
  display: grid;
  gap: 8px;
  max-width: min(360px, calc(100vw - 32px));
  pointer-events: none;
}
.data-update-notice {
  position: relative;
  padding: 16px;
  background: var(--surface-elevated);
  color: var(--text);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
  pointer-events: auto;
}
.data-update-notice strong {
  padding-right: 24px;
  display: block;
}
.data-update-notice p {
  margin: 10px 0;
  font-size: 13px;
}
.data-update-notice div {
  display: flex;
  gap: 8px;
  justify-content: flex-end;
}
.notice-close {
  position: absolute;
  top: 8px;
  right: 8px;
  padding: 4px;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  border: 0;
  cursor: pointer;
}
.notice-close:hover {
  color: var(--text-strong);
  background: var(--control-hover);
}
</style>
