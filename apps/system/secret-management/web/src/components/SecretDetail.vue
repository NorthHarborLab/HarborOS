<script setup lang="ts">
import { computed } from "vue";
import { X } from "lucide-vue-next";
import { highlightJson } from "../definitions/jsonHighlight";
import type { SecretData } from "../definitions/types";
const props = defineProps<{ path: string; version: number; data: SecretData; canEdit: boolean }>();
const emit = defineEmits<{ close: []; edit: [] }>();
const formatted = computed(() => JSON.stringify(props.data, null, 2));
const tokens = computed(() => highlightJson(formatted.value));
</script>
<template>
  <aside class="secret-detail" aria-label="密钥详情">
    <header>
      <div>
        <strong>{{ path }}</strong
        ><span>版本 {{ version }}</span>
      </div>
      <button type="button" aria-label="关闭详情" @click="emit('close')"><X :size="18" /></button>
    </header>
    <pre
      data-testid="secret-json-viewer"
      aria-label="格式化 JSON"
    ><code><span v-for="(token,index) in tokens" :key="index" :class="`json-${token.kind}`">{{token.text}}</span></code></pre>
    <footer>
      <button v-if="canEdit" class="primary" type="button" @click="emit('edit')">编辑</button>
    </footer>
  </aside>
</template>
