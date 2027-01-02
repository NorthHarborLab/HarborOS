<script setup lang="ts">
import {
  CaseSensitive,
  ChevronDown,
  ChevronRight,
  FileCode2,
  Regex,
  Replace,
  ReplaceAll,
  Search,
  WholeWord,
} from "lucide-vue-next";
import type {
  DesktopDevEditorSearchFileMatch,
  DesktopDevEditorSearchLineMatch,
  DesktopDevEditorSearchResult,
  SearchFormState,
} from "../definitions/types";
import { splitSearchMatchPreview } from "../helpers/searchAndShortcuts";

const props = defineProps<{
  currentRootPath: string;
  canWrite: boolean;
  form: SearchFormState;
  loading: boolean;
  replaceBusy: boolean;
  result: DesktopDevEditorSearchResult | null;
  collapsedFiles: Record<string, boolean>;
}>();

const emit = defineEmits<{
  "update:form": [next: SearchFormState];
  search: [];
  "toggle-file": [relativePath: string];
  "open-match": [payload: { relativePath: string; match: DesktopDevEditorSearchLineMatch }];
  "replace-file": [fileMatch: DesktopDevEditorSearchFileMatch];
  "replace-all": [];
}>();

function patchForm<K extends keyof SearchFormState>(key: K, value: SearchFormState[K]): void {
  emit("update:form", {
    ...props.form,
    [key]: value,
  });
}

function onQueryInput(event: Event): void {
  patchForm("query", (event.target as HTMLInputElement).value);
}

function onReplacementInput(event: Event): void {
  patchForm("replacement", (event.target as HTMLInputElement).value);
}

function onIncludeInput(event: Event): void {
  patchForm("includePattern", (event.target as HTMLInputElement).value);
}

function onExcludeInput(event: Event): void {
  patchForm("excludePattern", (event.target as HTMLInputElement).value);
}

function getSegments(match: DesktopDevEditorSearchLineMatch) {
  return splitSearchMatchPreview(match);
}
</script>

<template>
  <section class="cs-sidebar-pane" aria-label="全局搜索与替换">
    <header class="cs-sidebar-header">
      <div class="cs-sidebar-title-wrap">
        <span class="cs-sidebar-title">全局搜索与替换</span>
      </div>
      <div class="cs-sidebar-actions">
        <button
          type="button"
          class="cs-toggle-chip"
          :class="{ 'is-active': props.form.showReplace }"
          title="展开或收起替换栏"
          @click="patchForm('showReplace', !props.form.showReplace)"
        >
          <Replace :size="14" />
          <span>替换</span>
        </button>
      </div>
    </header>

    <form class="cs-search-form" role="search" @submit.prevent="emit('search')">
      <div class="cs-composite-search">
        <Search :size="14" class="cs-search-lead-icon" />
        <input
          type="text"
          class="cs-composite-input"
          placeholder="在工作区中搜索关键字…"
          aria-label="搜索关键字"
          :value="props.form.query"
          :disabled="!props.currentRootPath"
          @input="onQueryInput"
        />
        <button
          type="button"
          class="cs-search-flag-btn"
          :class="{ 'is-active': props.form.caseSensitive }"
          title="区分大小写 (Aa)"
          aria-label="区分大小写"
          :aria-pressed="props.form.caseSensitive"
          @click="patchForm('caseSensitive', !props.form.caseSensitive)"
        >
          <CaseSensitive :size="14" />
        </button>
        <button
          type="button"
          class="cs-search-flag-btn"
          :class="{ 'is-active': props.form.wholeWord }"
          title="全字匹配"
          aria-label="全字匹配"
          :aria-pressed="props.form.wholeWord"
          @click="patchForm('wholeWord', !props.form.wholeWord)"
        >
          <WholeWord :size="14" />
        </button>
        <button
          type="button"
          class="cs-search-flag-btn"
          :class="{ 'is-active': props.form.isRegex }"
          title="使用正则表达式 (.*)"
          aria-label="使用正则表达式"
          :aria-pressed="props.form.isRegex"
          @click="patchForm('isRegex', !props.form.isRegex)"
        >
          <Regex :size="14" />
        </button>
      </div>

      <div v-if="props.form.showReplace" class="cs-replace-row">
        <input
          type="text"
          class="cs-field-input"
          placeholder="替换为…"
          aria-label="替换为文本"
          :value="props.form.replacement"
          :disabled="!props.currentRootPath || !props.canWrite"
          @input="onReplacementInput"
        />
      </div>

      <div class="cs-filter-grid">
        <label class="cs-mini-field">
          <span>包含路径</span>
          <input
            type="text"
            class="cs-field-input"
            placeholder="例如 src/**/*.ts"
            :value="props.form.includePattern"
            :disabled="!props.currentRootPath"
            @input="onIncludeInput"
          />
        </label>
        <label class="cs-mini-field">
          <span>排除路径</span>
          <input
            type="text"
            class="cs-field-input"
            placeholder="例如 **/*.test.ts"
            :value="props.form.excludePattern"
            :disabled="!props.currentRootPath"
            @input="onExcludeInput"
          />
        </label>
      </div>

      <div class="cs-search-submit-row">
        <button
          type="submit"
          class="button primary cs-toolbar-btn"
          :disabled="!props.currentRootPath || !props.form.query.trim() || props.loading"
        >
          <Search :size="14" />
          <span>{{ props.loading ? "搜索中…" : "全文搜索" }}</span>
        </button>

        <button
          v-if="props.form.showReplace && props.canWrite"
          type="button"
          class="button cs-toolbar-btn"
          :disabled="
            !props.currentRootPath ||
            !props.result ||
            props.result.totalMatches === 0 ||
            props.replaceBusy
          "
          title="在全部命中文件中批量替换"
          @click="emit('replace-all')"
        >
          <ReplaceAll :size="14" />
          <span>全部替换</span>
        </button>
      </div>
    </form>

    <div v-if="props.result" class="cs-search-summary">
      <span class="cs-tabular">
        {{ props.result.totalMatches }} 处匹配（{{ props.result.filesMatched }} 个文件）
      </span>
      <span class="cs-search-duration cs-tabular">{{ props.result.durationMs }} ms</span>
      <span v-if="props.result.truncated" class="cs-truncated-tag">结果已截断</span>
    </div>

    <div v-if="!props.currentRootPath" class="cs-sidebar-empty">
      <p>请先选择工作区后再执行多核全文搜索。</p>
    </div>

    <div v-else-if="props.result && props.result.files.length === 0" class="cs-sidebar-empty">
      <p>未找到与“{{ props.result.query }}”匹配的内容。</p>
    </div>

    <div v-else-if="props.result" class="cs-search-results">
      <div v-for="file in props.result.files" :key="file.relativePath" class="cs-search-file-group">
        <div
          class="cs-search-file-header"
          role="button"
          tabindex="0"
          @click="emit('toggle-file', file.relativePath)"
          @keydown.enter.prevent="emit('toggle-file', file.relativePath)"
        >
          <ChevronRight v-if="props.collapsedFiles[file.relativePath]" :size="14" />
          <ChevronDown v-else :size="14" />
          <FileCode2 :size="14" class="cs-search-file-icon" />
          <span class="cs-search-file-path" :title="file.relativePath">
            {{ file.relativePath }}
          </span>
          <button
            v-if="props.canWrite"
            type="button"
            class="cs-tree-action-btn"
            title="仅在此文件中执行替换"
            aria-label="仅在此文件中执行替换"
            :disabled="props.replaceBusy"
            @click.stop="emit('replace-file', file)"
          >
            <Replace :size="12" />
          </button>
          <span class="cs-count-pill cs-tabular">{{ file.matches.length }}</span>
        </div>

        <div v-if="!props.collapsedFiles[file.relativePath]" class="cs-search-match-list">
          <button
            v-for="(match, idx) in file.matches"
            :key="`${file.relativePath}:${match.line}:${match.column}:${idx}`"
            type="button"
            class="cs-search-match-row"
            :title="`跳转到第 ${match.line} 行，第 ${match.column} 列`"
            @click="emit('open-match', { relativePath: file.relativePath, match })"
          >
            <span class="cs-search-line-no cs-tabular">{{ match.line }}:{{ match.column }}</span>
            <span class="cs-search-line-text">
              <span>{{ getSegments(match).before }}</span>
              <mark class="cs-search-highlight">{{ getSegments(match).match }}</mark>
              <span>{{ getSegments(match).after }}</span>
            </span>
          </button>
        </div>
      </div>
    </div>
  </section>
</template>
