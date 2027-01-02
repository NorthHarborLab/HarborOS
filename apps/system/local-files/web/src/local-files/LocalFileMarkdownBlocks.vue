<script setup lang="ts">
import { copyTextToClipboard, clipboardMessage, useAppFeedback } from "@mistyberry/desktop-sdk";
import { AlertCircle, AlertTriangle, Check, Copy, Flame, Info, Lightbulb } from "lucide-vue-next";
import { ref } from "vue";
import LocalFileMarkdownInlines from "./LocalFileMarkdownInlines.vue";
import type { MarkdownAlertKind, MarkdownBlock } from "./markdownAst";
import { TOKEN_COLOR_VARS } from "./syntaxHighlight";

defineProps<{
  blocks: MarkdownBlock[];
}>();

const feedback = useAppFeedback();
const copiedIdx = ref<number | null>(null);
let copyTimer: number | undefined;

const ALERT_ICONS = {
  note: Info,
  tip: Lightbulb,
  important: AlertCircle,
  warning: AlertTriangle,
  caution: Flame,
} as const satisfies Record<MarkdownAlertKind, unknown>;

async function copyCode(code: string, idx: number): Promise<void> {
  try {
    if (!(await copyTextToClipboard(code))) {
      await feedback.tip.error(clipboardMessage("copyFailed"));
      return;
    }
    copiedIdx.value = idx;
    if (copyTimer !== undefined) window.clearTimeout(copyTimer);
    copyTimer = window.setTimeout(() => {
      copiedIdx.value = null;
    }, 1600);
  } catch {
    copiedIdx.value = null;
  }
}
</script>

<template>
  <template v-for="(block, idx) in blocks" :key="idx">
    <h1 v-if="block.kind === 'heading' && block.level === 1" :id="block.id" class="lf-md-h1">
      <LocalFileMarkdownInlines :inlines="block.children" />
    </h1>
    <h2 v-else-if="block.kind === 'heading' && block.level === 2" :id="block.id" class="lf-md-h2">
      <LocalFileMarkdownInlines :inlines="block.children" />
    </h2>
    <h3 v-else-if="block.kind === 'heading' && block.level === 3" :id="block.id" class="lf-md-h3">
      <LocalFileMarkdownInlines :inlines="block.children" />
    </h3>
    <h4 v-else-if="block.kind === 'heading' && block.level >= 4" :id="block.id" class="lf-md-h4">
      <LocalFileMarkdownInlines :inlines="block.children" />
    </h4>

    <p v-else-if="block.kind === 'paragraph'" class="lf-md-p">
      <LocalFileMarkdownInlines :inlines="block.children" />
    </p>

    <div v-else-if="block.kind === 'code'" class="lf-md-codeblock">
      <div class="lf-md-codehead">
        <span class="lf-mono">{{ block.rawLanguage || block.language }}</span>
        <button type="button" class="lf-mini-btn" @click="copyCode(block.code, idx)">
          <Check v-if="copiedIdx === idx" :size="12" />
          <Copy v-else :size="12" />
          {{ copiedIdx === idx ? "已复制" : "复制" }}
        </button>
      </div>
      <div class="lf-code-viewer">
        <div v-for="line in block.lines" :key="line.lineNumber" class="lf-code-line">
          <span class="lf-code-gutter lf-num">{{ line.lineNumber }}</span>
          <span class="lf-code-tokens">
            <template v-if="line.tokens.length">
              <span
                v-for="(token, tIdx) in line.tokens"
                :key="tIdx"
                :style="{ color: TOKEN_COLOR_VARS[token.kind] }"
                >{{ token.text }}</span
              >
            </template>
            <span v-else>{{ " " }}</span>
          </span>
        </div>
      </div>
    </div>

    <div v-else-if="block.kind === 'table'" class="lf-md-table-wrap">
      <table class="lf-md-table">
        <thead>
          <tr>
            <th
              v-for="(cell, cIdx) in block.headers"
              :key="cIdx"
              :style="{ textAlign: block.alignments[cIdx] ?? 'left' }"
            >
              <LocalFileMarkdownInlines :inlines="cell" />
            </th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(row, rIdx) in block.rows" :key="rIdx">
            <td
              v-for="(cell, cIdx) in row"
              :key="cIdx"
              :style="{ textAlign: block.alignments[cIdx] ?? 'left' }"
            >
              <LocalFileMarkdownInlines :inlines="cell" />
            </td>
          </tr>
        </tbody>
      </table>
    </div>

    <div v-else-if="block.kind === 'alert'" class="lf-md-alert" :data-alert="block.alertType">
      <div class="lf-md-alert-head">
        <component :is="ALERT_ICONS[block.alertType]" :size="14" />
        <strong>{{ block.title }}</strong>
      </div>
      <div class="lf-md-alert-body">
        <LocalFileMarkdownBlocks :blocks="block.blocks" />
      </div>
    </div>

    <blockquote v-else-if="block.kind === 'blockquote'" class="lf-md-quote">
      <LocalFileMarkdownBlocks :blocks="block.blocks" />
    </blockquote>

    <ol v-else-if="block.kind === 'list' && block.ordered" class="lf-md-list" :start="block.start">
      <li v-for="(item, iIdx) in block.items" :key="iIdx" class="lf-md-li">
        <div class="lf-md-li-line">
          <input
            v-if="item.checked !== null"
            type="checkbox"
            class="lf-md-task-check"
            :checked="item.checked"
            disabled
          />
          <span><LocalFileMarkdownInlines :inlines="item.children" /></span>
        </div>
        <LocalFileMarkdownBlocks v-if="item.blocks.length" :blocks="item.blocks" />
      </li>
    </ol>

    <ul v-else-if="block.kind === 'list'" class="lf-md-list">
      <li
        v-for="(item, iIdx) in block.items"
        :key="iIdx"
        class="lf-md-li"
        :class="{ 'is-task': item.checked !== null }"
      >
        <div class="lf-md-li-line">
          <input
            v-if="item.checked !== null"
            type="checkbox"
            class="lf-md-task-check"
            :checked="item.checked"
            disabled
          />
          <span><LocalFileMarkdownInlines :inlines="item.children" /></span>
        </div>
        <LocalFileMarkdownBlocks v-if="item.blocks.length" :blocks="item.blocks" />
      </li>
    </ul>

    <hr v-else-if="block.kind === 'hr'" class="lf-md-hr" />
  </template>
</template>
