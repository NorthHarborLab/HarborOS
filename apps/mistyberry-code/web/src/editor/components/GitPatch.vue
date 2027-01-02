<script setup lang="ts">
import { X, FileDiff } from "lucide-vue-next";
import type { GitPatchFile } from "../helpers/gitLog";
defineProps<{ file: GitPatchFile }>();
const emit = defineEmits<{ close: [] }>();
</script>
<template>
  <header>
    <FileDiff :size="15" /><strong :title="file.path">{{ file.path }}</strong
    ><code>{{ file.hash }}</code>
    <button
      type="button"
      class="hw-icon"
      aria-label="关闭差异预览"
      title="关闭差异预览"
      @click="emit('close')"
    >
      <X :size="16" />
    </button>
  </header>
  <div :key="file.hash + file.path" class="gl-patch">
    <p v-if="file.truncated" class="hw-note">提交补丁过大，服务端仅返回了部分内容。</p>
    <p v-if="!file.diff" class="hw-note">此文件没有可显示的补丁。</p>
    <pre
      v-else
    ><span v-for="(line,index) in file.diff.split('\n')" :key="index" :data-sign="line[0]">{{line || ' '}}</span></pre>
  </div>
</template>
<style scoped>
.gl-patch {
  flex: 1;
  overflow: auto;
  background: var(--surface);
}
pre {
  margin: 0;
  width: max-content;
  min-width: 100%;
  font: 13px/1.65 var(--font-mono);
  tab-size: 4;
  counter-reset: lines;
}
pre span {
  display: block;
  padding-right: 12px;
}
pre span::before {
  display: inline-block;
  counter-increment: lines;
  content: counter(lines);
  color: var(--text-muted);
  width: 4em;
  text-align: right;
  padding-right: 14px;
  user-select: none;
}
[data-sign="+"] {
  background: color-mix(in srgb, var(--success) 16%, transparent);
}
[data-sign="-"] {
  background: color-mix(in srgb, var(--danger) 14%, transparent);
}
[data-sign="@"] {
  background: var(--accent-soft);
  color: var(--accent-text);
}
</style>
