<script setup lang="ts">
import { sanitizeMarkdownUrl, type MarkdownInline } from "./markdownAst";

defineProps<{
  inlines: MarkdownInline[];
}>();
</script>

<template>
  <template v-for="(item, idx) in inlines" :key="idx">
    <template v-if="item.kind === 'text'">{{ item.text }}</template>
    <strong v-else-if="item.kind === 'bold'">
      <LocalFileMarkdownInlines :inlines="item.children" />
    </strong>
    <em v-else-if="item.kind === 'italic'">
      <LocalFileMarkdownInlines :inlines="item.children" />
    </em>
    <del v-else-if="item.kind === 'strikethrough'">
      <LocalFileMarkdownInlines :inlines="item.children" />
    </del>
    <code v-else-if="item.kind === 'code'" class="lf-md-inline-code">{{ item.text }}</code>
    <template v-else-if="item.kind === 'link'">
      <a
        v-if="sanitizeMarkdownUrl(item.href)"
        :href="sanitizeMarkdownUrl(item.href)!"
        :aria-label="item.title"
        target="_blank"
        rel="noopener noreferrer"
        class="lf-md-link"
      >
        <LocalFileMarkdownInlines :inlines="item.children" />
      </a>
      <span v-else class="lf-muted">
        <LocalFileMarkdownInlines :inlines="item.children" />
      </span>
    </template>
    <template v-else-if="item.kind === 'image'">
      <img
        v-if="sanitizeMarkdownUrl(item.src)"
        :src="sanitizeMarkdownUrl(item.src)!"
        :alt="item.alt"
        class="lf-md-image"
        loading="lazy"
      />
      <span v-else class="lf-md-img-fallback">[图片: {{ item.alt || item.src }}]</span>
    </template>
    <br v-else-if="item.kind === 'linebreak'" />
  </template>
</template>
