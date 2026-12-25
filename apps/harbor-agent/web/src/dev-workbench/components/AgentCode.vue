<script setup lang="ts">
import { shallowRef, watch } from "vue";
import { Copy } from "lucide-vue-next";
import type { HighlightPart } from "../helpers/highlight";
import InlinePatch from "./InlinePatch.vue";
const props = defineProps<{ language: string; code: string }>();
const emit = defineEmits<{ "copy-code": [text: string] }>();
const tokens = shallowRef<HighlightPart[]>([]);
const patch = () => /^(diff|patch)\b/iu.test(props.language);
watch(
  () => [props.language, props.code],
  (_, __, invalidate) => {
    tokens.value = [];
    if (patch() || props.code.length > 24000 || props.language === "text") return;
    let valid = true;
    const timer = setTimeout(() => {
      void import("../helpers/highlight")
        .then((mod) => {
          if (valid) tokens.value = mod.highlight(props.language, props.code);
        })
        .catch(() => {
          if (valid) tokens.value = [];
        });
    }, 90);
    invalidate(() => {
      valid = false;
      clearTimeout(timer);
    });
  },
  { immediate: true },
);
</script>
<template>
  <div class="dw-code-fence">
    <div class="dw-code-fence-head">
      <span class="dw-mono dw-truncate">{{ language }}</span>
      <button type="button" class="dw-mini-btn" @click="emit('copy-code', code)">
        <Copy :size="14" /><span>复制代码</span>
      </button>
    </div>
    <InlinePatch v-if="patch()" :source="code" kind="update" path="补丁预览" :truncated="false" />
    <pre
      v-else
      class="dw-code-fence-pre dw-mono"
    ><code v-if="tokens.length"><span v-for="(part,i) in tokens" :key="i" :class="part.className">{{part.text}}</span></code><code v-else>{{code}}</code></pre>
  </div>
</template>
