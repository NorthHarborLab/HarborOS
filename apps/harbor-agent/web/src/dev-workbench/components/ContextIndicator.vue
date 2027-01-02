<script setup lang="ts">
import { desktopLocale } from "@mistyberry/desktop-sdk";
import { computed } from "vue";
import { Minimize2 } from "lucide-vue-next";
import ComposerPopover from "./ComposerPopover.vue";
import type { contextWindow } from "../helpers/contextWindow";
const props = defineProps<{
  usage: ReturnType<typeof contextWindow>;
  compact: boolean;
  disabled: boolean;
}>();
defineEmits<{ compact: [] }>();
const percent = computed(() => props.usage?.percent);
const title = computed(
  () =>
    "上下文窗口" +
    (percent.value == null
      ? ""
      : " · " + (props.usage?.estimated ? "约 " : "") + percent.value + "% 已用"),
);
const number = computed(() => new Intl.NumberFormat(desktopLocale.value));
</script>
<template>
  <ComposerPopover :label="title" test-id="context-window">
    <template #button
      ><svg class="dw-context-ring" width="16" height="16" viewBox="0 0 18 18" aria-hidden="true">
        <circle
          cx="9"
          cy="9"
          r="7"
          fill="none"
          stroke="currentColor"
          opacity=".22"
          stroke-width="2"
        />
        <circle
          v-if="percent != null"
          cx="9"
          cy="9"
          r="7"
          fill="none"
          stroke="currentColor"
          stroke-width="2.3"
          transform="rotate(-90 9 9)"
          pathLength="100"
          :stroke-dasharray="percent + ' 100'"
        /></svg
    ></template>
    <template #default="{ close }">
      <div class="dw-context-sheet">
        <strong>{{ title }}</strong>
        <span v-if="usage?.used != null"
          >{{ number.format(usage.used) }}
          {{ usage.size ? " / " + number.format(usage.size) : "" }} tokens</span
        >
        <span v-else-if="usage?.recent != null"
          >最近调用 {{ number.format(usage.recent) }} tokens，未报告上下文占用</span
        >
        <span v-else>等待引擎报告上下文占用</span>
        <small v-if="usage?.estimated">根据最近一次调用估算，实际占用可能不同。</small>
        <button
          v-if="compact"
          class="dw-choice-row"
          type="button"
          data-testid="compact-session-btn"
          :disabled="disabled"
          @click="
            close();
            $emit('compact');
          "
        >
          <Minimize2 :size="14" />压缩上下文
        </button>
      </div>
    </template>
  </ComposerPopover>
</template>
