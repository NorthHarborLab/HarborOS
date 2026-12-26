<script setup lang="ts">
import { computed, ref } from "vue";
import {
  breakpoint,
  debugActions,
  inspectName,
  type DebugEngine,
  type MarkerRequest,
} from "../helpers/debugSession";
const props = defineProps<{
  engine: DebugEngine;
  lines: readonly number[];
  sent: ReadonlySet<number>;
  checking: boolean;
  dirty?: boolean;
  markerError: string;
  markerStatus: string;
}>();
const emit = defineEmits<{
  start: [];
  send: [command: string];
  marker: [request: MarkerRequest];
  reveal: [line: number];
}>();
const markers = computed(() => {
  const live = new Set(props.lines);
  return [...new Set([...live, ...props.sent])]
    .sort((a, b) => a - b)
    .map((line) => ({ line, marked: live.has(line), sent: props.sent.has(line) }));
});
const line = ref("");
const name = ref("");
const stopAt = computed(() => breakpoint(props.engine, line.value));
const inspect = computed(() => inspectName(props.engine, name.value));
</script>
<template>
  <div class="debug-tools" role="group" aria-label="调试命令">
    <template v-if="engine === 'gdb'">
      <span>仅在 (gdb) 下发送，退出时可能需要输入 y</span>
      <button
        class="button"
        type="button"
        :disabled="checking || dirty"
        data-testid="debug-start"
        title="复核源码与程序后发送 start，运行至 main"
        @click="emit('start')"
      >
        启动
      </button>
    </template>
    <span v-else>仅在 {{ engine === "node" ? "debug>" : "(Pdb)" }} 暂停时发送</span>
    <input
      v-model="line"
      aria-label="断点行号"
      inputmode="numeric"
      maxlength="7"
      placeholder="行号"
    />
    <button
      type="button"
      class="button"
      :disabled="!stopAt"
      :title="stopAt || '输入正整数'"
      @click="emit('send', stopAt)"
    >
      加断点
    </button>
    <button
      type="button"
      class="button"
      v-for="action in debugActions"
      :key="action.label"
      :title="action[engine]"
      @click="emit('send', action[engine])"
    >
      {{ action.label }}
    </button>
    <input
      v-model="name"
      aria-label="变量名"
      autocomplete="off"
      spellcheck="false"
      maxlength="100"
      placeholder="变量名"
    />
    <button
      type="button"
      class="button"
      :disabled="!inspect"
      :title="inspect || '输入单个变量名'"
      @click="emit('send', inspect)"
    >
      查看变量
    </button>
    <div class="debug-markers" v-if="markers.length" role="group" aria-label="入口文件断点">
      <span>入口断点</span>
      <div class="debug-marker" v-for="item in markers" :key="item.line">
        <button
          v-if="item.marked"
          class="button"
          type="button"
          :data-testid="'debug-reveal-' + item.line"
          :title="'在编辑器定位第 ' + item.line + ' 行'"
          @click="emit('reveal', item.line)"
        >
          第 {{ item.line }} 行
        </button>
        <span v-else>第 {{ item.line }} 行 · 待清除</span>
        <button
          v-if="item.marked"
          class="button"
          type="button"
          :data-testid="'debug-apply-' + item.line"
          :aria-label="'应用第 ' + item.line + ' 行断点'"
          :disabled="checking || dirty"
          @click="emit('marker', { action: 'apply', line: item.line })"
        >
          {{ item.sent ? "重新应用" : "应用" }}
        </button>
        <button
          v-if="item.sent"
          class="button"
          type="button"
          :data-testid="'debug-clear-' + item.line"
          :aria-label="'清除第 ' + item.line + ' 行断点'"
          title="清除调试器该行断点，保留编辑器标记"
          :disabled="checking || dirty"
          @click="emit('marker', { action: 'clear', line: item.line })"
        >
          清除
        </button>
      </div>
    </div>
    <span v-if="dirty && (markers.length || engine === 'gdb')">请先保存修改</span>
    <span v-else-if="checking">正在核对入口…</span>
    <span v-if="markerError" role="alert" class="dw-field-error">{{ markerError }}</span>
    <span v-else-if="markerStatus" role="status">{{ markerStatus }}</span>
  </div>
</template>
<style scoped>
.debug-tools {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 4px;
  padding: 5px 8px;
  border-bottom: 1px solid var(--border-strong);
  font-size: 12px;
  color: var(--text-muted);
  max-height: 35%;
  overflow: auto;
}
.debug-tools input,
.debug-tools .button {
  height: 28px;
  padding: 0 7px;
}
.debug-tools input {
  width: 90px;
  box-sizing: border-box;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text-strong);
  font-size: 13px;
  font-family: var(--font-mono);
}
.debug-tools input:first-of-type {
  width: 68px;
}
.debug-markers,
.debug-marker {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 4px;
  font-variant-numeric: tabular-nums;
}
.debug-marker {
  border-inline-start: 1px solid var(--border-strong);
  padding-inline-start: 6px;
}
.debug-tools [role="alert"] {
  overflow-wrap: anywhere;
}
</style>
