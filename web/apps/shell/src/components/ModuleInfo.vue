<script setup lang="ts">
import type { AppManifest } from "@desktop/core";

defineProps<{ app: AppManifest }>();
defineEmits<{ close: [] }>();
</script>

<template>
  <aside class="module-info" aria-label="模块信息">
    <header>
      <strong>模块信息</strong><button aria-label="关闭模块信息" @click="$emit('close')">×</button>
    </header>
    <dl>
      <div>
        <dt>名称</dt>
        <dd>{{ app.name }}</dd>
      </div>
      <div>
        <dt>包名</dt>
        <dd class="mono">{{ app.packageName || app.id }}</dd>
      </div>
      <div>
        <dt>版本</dt>
        <dd class="mono">{{ app.version }}</dd>
      </div>
      <div>
        <dt>桌面协议</dt>
        <dd class="mono">v{{ app.protocolVersion }}</dd>
      </div>
      <div>
        <dt>最小窗口</dt>
        <dd class="mono">{{ app.minSize.width }} × {{ app.minSize.height }}</dd>
      </div>
      <div class="module-description">
        <dt>说明</dt>
        <dd>{{ app.description || "暂无说明" }}</dd>
      </div>
    </dl>
  </aside>
</template>

<style scoped>
.module-info {
  position: absolute;
  z-index: 4;
  top: 42px;
  right: 8px;
  width: min(320px, calc(100% - 16px));
  padding: 12px;
  color: var(--text);
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
}
header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;
}
header button {
  width: 28px;
  height: 28px;
  border: 0;
  border-radius: 4px;
  color: var(--text-muted);
  background: transparent;
  font-size: 18px;
  cursor: pointer;
}
header button:hover {
  color: var(--text-strong);
  background: var(--control-hover);
}
dl {
  margin: 0;
}
dl div {
  display: grid;
  grid-template-columns: 76px minmax(0, 1fr);
  gap: 8px;
  padding: 6px 0;
  border-top: 1px solid var(--border);
}
dt {
  color: var(--text-muted);
  font-size: 12px;
}
dd {
  min-width: 0;
  margin: 0;
  overflow-wrap: anywhere;
  font-size: 12px;
}
.module-description dd {
  line-height: 1.55;
}
.mono {
  font-family: var(--font-mono);
  font-variant-numeric: tabular-nums;
}
</style>
