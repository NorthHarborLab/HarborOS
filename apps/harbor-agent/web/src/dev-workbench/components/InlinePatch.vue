<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { parsePatch } from "../helpers/activity";
const props = defineProps<{ source: string; kind: string; path: string; truncated: boolean }>();
const patch = computed(() => parsePatch(props.source, props.kind));
const page = ref(0);
const pageSize = 150;
const last = computed(() => Math.max(0, Math.ceil(patch.value.rows.length / pageSize) - 1));
const visible = computed(() =>
  patch.value.rows.slice(page.value * pageSize, (page.value + 1) * pageSize),
);
const canvas = ref<HTMLElement>();
watch(patch, () => {
  page.value = 0;
});
watch(page, () => canvas.value?.scrollTo(0, 0));
</script>
<template>
  <section class="dw-patch" :aria-label="path">
    <div class="dw-patch-meta">
      <strong class="dw-mono">{{ path }}</strong>
      <span class="dw-patch-add">+{{ patch.added }}</span
      ><span class="dw-patch-delete">−{{ patch.removed }}</span>
      <span v-if="truncated">差异已截断</span>
    </div>
    <div v-if="visible.length" ref="canvas" class="dw-patch-lines dw-mono" tabindex="0">
      <div v-for="(row, i) in visible" :key="i" :class="'dw-patch-' + row.change">
        <span aria-hidden="true">{{ row.old }}</span
        ><span aria-hidden="true">{{ row.next }}</span
        ><code>{{ row.body }}</code>
      </div>
    </div>
    <p v-else class="dw-field-hint">引擎未提供差异正文</p>
    <div v-if="last" class="dw-patch-pages">
      <button type="button" class="button" :disabled="!page" @click="page--">上一页</button>
      <span>{{ page + 1 }} / {{ last + 1 }}</span>
      <button type="button" class="button" :disabled="page >= last" @click="page++">下一页</button>
    </div>
  </section>
</template>
