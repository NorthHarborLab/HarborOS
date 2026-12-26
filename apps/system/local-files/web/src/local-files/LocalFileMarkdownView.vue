<script setup lang="ts">
import { computed } from "vue";
import LocalFileMarkdownBlocks from "./LocalFileMarkdownBlocks.vue";
import { parseMarkdown } from "./markdownAst";

const props = defineProps<{
  markdown: string;
}>();

const blocks = computed(() => parseMarkdown(props.markdown));
</script>

<template>
  <article class="lf-md-preview">
    <div v-if="!blocks.length" class="lf-muted">（Markdown 内容为空）</div>
    <LocalFileMarkdownBlocks v-else :blocks="blocks" />
  </article>
</template>
