<script setup lang="ts">
import { t } from "../locale";
import type { DesktopRedisSaveKeyInput } from "@mistyberry/desktop-sdk";
import { Braces, Plus, RefreshCw, Save, Trash2 } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import type { DesktopRedisEntry, DesktopRedisKeyValue } from "../definitions/types";

const props = defineProps<{
  keyDetail: DesktopRedisKeyValue | null;
  loading: boolean;
  saving: boolean;
  readOnlyConnection: boolean;
  canWrite: boolean;
}>();

const emit = defineEmits<{
  reload: [];
  save: [input: DesktopRedisSaveKeyInput];
  "delete-key": [key: string];
  notify: [message: string, kind?: "success" | "error"];
}>();

interface EditableEntryRow {
  uid: number;
  field: string;
  value: string;
  score: string;
}

let entrySeq = 0;
const ttlInput = ref("-1");
const stringDraft = ref("");
const entryRows = ref<EditableEntryRow[]>([]);

const editable = computed(() => !props.readOnlyConnection && props.canWrite);

const normalizedType = computed(() => (props.keyDetail?.keyType ?? "").toLowerCase());

const isSupportedEditType = computed(() =>
  ["string", "hash", "list", "set", "zset"].includes(normalizedType.value),
);

function syncFromKeyDetail(detail: DesktopRedisKeyValue | null): void {
  if (!detail) {
    ttlInput.value = "-1";
    stringDraft.value = "";
    entryRows.value = [];
    return;
  }
  ttlInput.value =
    detail.ttlSeconds !== null && detail.ttlSeconds > 0 ? String(detail.ttlSeconds) : "-1";
  stringDraft.value = detail.stringValue ?? "";
  entryRows.value = detail.entries.map((entry) => ({
    uid: ++entrySeq,
    field: entry.field ?? "",
    value: entry.value,
    score: entry.score !== null ? String(entry.score) : "0",
  }));
}

watch(
  () => props.keyDetail,
  (next) => {
    syncFromKeyDetail(next);
  },
  { immediate: true },
);

function addEntryRow(): void {
  entryRows.value.push({
    uid: ++entrySeq,
    field: "",
    value: "",
    score: "0",
  });
}

function removeEntryRow(index: number): void {
  entryRows.value.splice(index, 1);
}

function moveListRow(index: number, delta: -1 | 1): void {
  const target = index + delta;
  if (target < 0 || target >= entryRows.value.length) return;
  const current = entryRows.value[index]!;
  entryRows.value[index] = entryRows.value[target]!;
  entryRows.value[target] = current;
}

function formatJsonValue(): void {
  try {
    const parsed: unknown = JSON.parse(stringDraft.value);
    stringDraft.value = JSON.stringify(parsed, null, 2);
    emit("notify", t("已格式化 JSON 字符串"));
  } catch {
    emit("notify", t("当前字符串不是合法的 JSON 文本"), "error");
  }
}

function handleSave(): void {
  const detail = props.keyDetail;
  if (!detail || !editable.value || props.saving) return;

  const rawTtl = String(ttlInput.value).trim();
  const parsedTtl = rawTtl === "" ? -1 : Number(rawTtl);
  if (!Number.isSafeInteger(parsedTtl) || parsedTtl < -1 || parsedTtl === 0) {
    emit("notify", t("TTL 秒数必须为正整数，或填 -1 表示永不过期"), "error");
    return;
  }

  const type = normalizedType.value;
  if (type === "string") {
    emit("save", {
      key: detail.key,
      keyType: "string",
      stringValue: stringDraft.value,
      ttlSeconds: parsedTtl,
    });
    return;
  }

  if (entryRows.value.length === 0) {
    emit(
      "notify",
      t(
        `${type} 类型保存时至少需要保留 1 个成员条目（清空请直接删除该键）`,
        `Keep at least one member in the ${type} or delete the key`,
      ),
      "error",
    );
    return;
  }

  const entries: DesktopRedisEntry[] = [];
  for (const row of entryRows.value) {
    if (type === "hash") {
      if (!row.field.trim()) {
        emit("notify", t("hash 类型字段名 (Field) 不能为空"), "error");
        return;
      }
      entries.push({ field: row.field, value: row.value, score: null });
    } else if (type === "zset") {
      const scoreNum = Number(String(row.score).trim() || "0");
      if (!Number.isFinite(scoreNum)) {
        emit(
          "notify",
          t(`zset 分值 "${row.score}" 不是有效数字`, `Invalid score "${row.score}"`),
          "error",
        );
        return;
      }
      entries.push({ field: null, value: row.value, score: scoreNum });
    } else {
      entries.push({ field: null, value: row.value, score: null });
    }
  }

  emit("save", {
    key: detail.key,
    keyType: type,
    entries,
    ttlSeconds: parsedTtl,
  });
}
</script>

<template>
  <section class="db-redis-editor-pane" :aria-label="t('Redis 键值详情与编辑器')">
    <div v-if="loading && !keyDetail" class="db-pane-placeholder">{{ t("正在读取键值详情…") }}</div>

    <div v-else-if="!keyDetail" class="db-pane-placeholder">
      {{ t("在左侧键树或列表中点击任意 Redis 键查看其类型、TTL 与成员详情。") }}
    </div>

    <template v-else>
      <div class="db-pane-actionbar db-redis-key-header">
        <div class="db-actionbar-left db-min-w-0">
          <span class="db-pill" data-tone="info">{{ keyDetail.keyType.toUpperCase() }}</span>
          <strong class="db-redis-key-title db-mono">
            {{ keyDetail.key }}
          </strong>
          <span v-if="keyDetail.size !== null" class="db-stat-chip db-tabular">
            {{
              normalizedType === "string"
                ? `${keyDetail.size} B`
                : t(`${keyDetail.size} 项`, `${keyDetail.size} items`)
            }}
          </span>
        </div>

        <div class="db-actionbar-right">
          <label class="db-inline-control">
            <span>{{ t("TTL(秒)") }}</span>
            <input
              v-model="ttlInput"
              type="number"
              class="db-compact-input db-ttl-input db-mono db-tabular"
              :disabled="!editable || !isSupportedEditType || saving"
              :aria-label="t('-1 表示永不过期，正整数表示过期秒数')"
            />
          </label>

          <button
            v-if="normalizedType === 'string'"
            type="button"
            class="button db-toolbar-btn"
            :aria-description="t('尝试按 JSON 美化缩进')"
            @click="formatJsonValue"
          >
            <Braces :size="14" />
            <span>{{ t("JSON 格式化") }}</span>
          </button>

          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="loading || saving"
            :aria-description="t('重新读取该键最新值与 TTL')"
            @click="emit('reload')"
          >
            <RefreshCw :size="14" :class="{ 'db-spin': loading }" />
            <span>{{ t("刷新") }}</span>
          </button>

          <button
            v-if="isSupportedEditType"
            type="button"
            class="button db-toolbar-btn primary"
            :disabled="!editable || saving"
            :aria-description="
              editable ? t('保存键值与 TTL（将触发 428 二次确认）') : t('只读连接，无法修改键值')
            "
            data-testid="btn-redis-save-key"
            @click="handleSave"
          >
            <Save :size="14" />
            <span>{{ saving ? t("保存中…") : t("保存更改") }}</span>
          </button>

          <button
            type="button"
            class="button db-toolbar-btn db-danger-btn"
            :disabled="!editable || saving"
            :aria-description="
              editable ? t('删除当前 Redis 键（将触发 428 二次确认）') : t('只读连接，无法删除键')
            "
            data-testid="btn-redis-delete-key"
            @click="emit('delete-key', keyDetail.key)"
          >
            <Trash2 :size="14" />
            <span>{{ t("删除键") }}</span>
          </button>
        </div>
      </div>

      <!-- String 编辑器 -->
      <div v-if="normalizedType === 'string'" class="db-redis-string-body">
        <textarea
          v-model="stringDraft"
          class="db-redis-textarea db-mono"
          :readonly="!editable || saving"
          :placeholder="t('（空字符串）')"
          :aria-label="t('Redis 字符串键值内容')"
        />
      </div>

      <!-- Hash / List / Set / ZSet / Stream 成员表格编辑器 -->
      <div v-else class="db-redis-collection-body">
        <div v-if="isSupportedEditType" class="db-redis-collection-bar">
          <span class="db-muted-text db-tabular">
            {{ entryRows.length }} {{ t("个条目（保存时整体替换并设置 TTL）") }}
          </span>
          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="!editable || saving"
            @click="addEntryRow"
          >
            <Plus :size="14" />
            <span>{{ t("新增条目") }}</span>
          </button>
        </div>

        <div class="db-redis-table-scroll">
          <table class="db-entries-table">
            <thead>
              <tr>
                <th class="db-col-seq">#</th>
                <th v-if="normalizedType === 'hash' || normalizedType === 'stream'">
                  {{ normalizedType === "stream" ? "Stream ID" : t("字段名 (Field)") }}
                </th>
                <th v-if="normalizedType === 'zset'" class="db-col-score">
                  {{ t("分值 (Score)") }}
                </th>
                <th>{{ t("成员值 (Value)") }}</th>
                <th v-if="isSupportedEditType" class="db-col-actions">{{ t("操作") }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="(row, idx) in entryRows" :key="row.uid">
                <td class="db-col-seq db-mono db-tabular">{{ idx }}</td>

                <td v-if="normalizedType === 'hash' || normalizedType === 'stream'">
                  <input
                    v-if="normalizedType === 'hash'"
                    v-model="row.field"
                    type="text"
                    class="db-cell-input db-mono"
                    :readonly="!editable || saving"
                    placeholder="Field"
                  />
                  <code v-else class="db-mono">{{ row.field }}</code>
                </td>

                <td v-if="normalizedType === 'zset'" class="db-col-score">
                  <input
                    v-model="row.score"
                    type="number"
                    step="any"
                    class="db-cell-input db-mono db-tabular"
                    :readonly="!editable || saving"
                  />
                </td>

                <td>
                  <input
                    v-if="isSupportedEditType"
                    v-model="row.value"
                    type="text"
                    class="db-cell-input db-mono"
                    :readonly="!editable || saving"
                    placeholder="Value"
                  />
                  <code v-else class="db-mono">{{ row.value }}</code>
                </td>

                <td v-if="isSupportedEditType" class="db-col-actions">
                  <div class="table-row-actions">
                    <template v-if="normalizedType === 'list'">
                      <button
                        type="button"
                        class="table-row-action"
                        :disabled="!editable || saving || idx === 0"
                        @click="moveListRow(idx, -1)"
                      >
                        {{ t("上移") }}
                      </button>
                      <button
                        type="button"
                        class="table-row-action"
                        :disabled="!editable || saving || idx === entryRows.length - 1"
                        @click="moveListRow(idx, 1)"
                      >
                        {{ t("下移") }}
                      </button>
                    </template>
                    <button
                      type="button"
                      class="table-row-action"
                      data-danger="true"
                      :disabled="!editable || saving"
                      @click="removeEntryRow(idx)"
                    >
                      {{ t("删除") }}
                    </button>
                  </div>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </template>
  </section>
</template>
