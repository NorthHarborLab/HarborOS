<script setup lang="ts">
import { computed } from "vue";
import {
  highlightCode,
  TOKEN_COLOR_VARS,
  type HighlightedLine,
  type HighlightLanguage,
} from "./syntaxHighlight";

const props = defineProps<{
  code: string;
  language: HighlightLanguage;
  wordWrap?: boolean;
}>();

const lines = computed<HighlightedLine[]>(() => highlightCode(props.code, props.language));
</script>

<template>
  <div class="lf-code-viewer" :class="{ 'wrap-lines': wordWrap }">
    <div v-for="line in lines" :key="line.lineNumber" class="lf-code-line">
      <span class="lf-code-gutter lf-num">{{ line.lineNumber }}</span>
      <span class="lf-code-tokens">
        <template v-if="line.tokens.length">
          <span
            v-for="(token, idx) in line.tokens"
            :key="idx"
            :style="{ color: TOKEN_COLOR_VARS[token.kind] }"
            >{{ token.text }}</span
          >
        </template>
        <span v-else>{{ " " }}</span>
      </span>
    </div>
  </div>
</template>
