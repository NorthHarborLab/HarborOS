<script setup lang="ts">
import { tAgent } from "../agentLocale";
import { Check } from "lucide-vue-next";
import type { DesktopDevSessionMode as Mode } from "@mistyberry/desktop-sdk";
import { formatModeLabel } from "../definitions/constants";
import ComposerPopover from "./ComposerPopover.vue";
defineProps<{ mode: Mode; modes: Mode[]; disabled: boolean; codex: boolean }>();
defineEmits<{ choose: [mode: Mode] }>();
const descriptions: Record<Mode, string> = {
  plan: "默认只读，写入工作区需请求批准",
  "accept-edits": "可直接编辑工作区文件，越界操作需请求批准",
  auto: "在工作区沙箱内自动执行，不请求提权",
  default: tAgent(
    "按原生策略执行，可能直接写入工作区",
    "Use the engine policy, which may write to this workspace",
  ),
  sandbox: "仅在受限的隔离环境执行任务",
};
function label(mode: Mode) {
  return mode === "accept-edits" ? "允许编辑" : formatModeLabel(mode);
}
</script>
<template>
  <ComposerPopover
    :label="'执行权限 · ' + label(mode)"
    :disabled="disabled"
    :warning="mode === 'auto'"
    test-id="composer-mode-select"
  >
    <template #button>{{ label(mode) }}</template>
    <template #default="{ close }">
      <div class="dw-permission-list">
        <div class="dw-choice-muted">如何批准 Agent 的操作？</div>
        <button
          type="button"
          v-for="m in modes"
          :key="m"
          class="dw-choice-row"
          :class="{ 'dw-choice-warning': m === 'auto' && mode === m }"
          :aria-pressed="mode === m"
          @click="
            $emit('choose', m);
            close();
          "
        >
          <span
            >{{ label(m)
            }}<small>{{
              !codex && m === "auto" ? "按当前引擎的自动执行策略处理请求" : descriptions[m]
            }}</small></span
          >
          <Check v-if="mode === m" :size="15" />
        </button>
      </div>
    </template>
  </ComposerPopover>
</template>
