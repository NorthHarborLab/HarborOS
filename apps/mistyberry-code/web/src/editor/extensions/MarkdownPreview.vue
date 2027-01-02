<script setup lang="ts">
import { computed } from "vue";
import { renderMarkdown } from "./markdown";
const props = defineProps<{ source: string }>();
const html = computed(() => renderMarkdown(props.source));
</script>
<template>
  <article class="he-markdown" aria-label="Markdown 预览" tabindex="0" v-html="html" />
</template>
<style>
.he-markdown {
  background: var(--surface);
  color: var(--text);
  font: 14px/1.72 var(--font-sans);
  padding: 14px 22px 56px;
  min-width: 0;
  height: 100%;
  box-sizing: border-box;
  overflow: auto;
  overflow-wrap: anywhere;
  user-select: text;
}
.he-markdown :is(h1, h2, h3, h4) {
  line-height: 1.45;
  color: var(--text-strong);
  margin: 1.1em 0 0.6em;
  font-size: 16px;
}
.he-markdown :is(h1, h2) {
  border-bottom: 1px solid var(--border);
  padding-bottom: 6px;
  font-size: 18px;
}
.he-markdown > :first-child {
  margin-top: 0;
}
.he-markdown code {
  font: 13px/1.6 var(--font-mono);
  background: var(--surface-muted);
  border-radius: 4px;
  padding: 2px 4px;
}
.he-markdown pre {
  padding: 12px;
  overflow: auto;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.he-markdown pre code {
  padding: 0;
}
.he-markdown blockquote {
  margin: 12px 0;
  padding: 0 14px;
  border-left: 3px solid var(--accent);
  color: var(--text-muted);
}
.he-markdown table {
  border-collapse: collapse;
}
.he-markdown :is(th, td) {
  padding: 5px 10px;
  border: 1px solid var(--border);
}
.he-markdown th {
  background: var(--surface-muted);
}
.he-markdown .he-link {
  color: var(--info);
}
.he-markdown .he-image {
  color: var(--text-muted);
}
</style>
