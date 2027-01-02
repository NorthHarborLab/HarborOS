<script setup lang="ts">
import { t } from "../locale";
import AppPageTransition from "@mistyberry/desktop-sdk/ui/AppPageTransition.vue";
import { formatDesktopTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import type { DesktopRedisSaveKeyInput } from "@mistyberry/desktop-sdk";
import { FolderTree, KeyRound, List, Plus, RefreshCw, Search, Server, X } from "lucide-vue-next";
import { computed, onMounted, reactive, ref, watch } from "vue";
import type { DbStudioApi } from "../api";
import type {
  DesktopDbConnection,
  DesktopRedisKeyItem,
  DesktopRedisKeyValue,
  RedisConsoleHistoryItem,
  RedisKeyDisplayMode,
  RedisWorkspaceTabMode,
} from "../definitions/types";
import { buildRedisKeyTree, formatRedisTtl } from "../helpers/redisTree";
import { extractErrorMessage } from "../helpers/writeConfirmation";
import RedisConsolePane from "./RedisConsolePane.vue";
import RedisKeyCreateModal from "./RedisKeyCreateModal.vue";
import RedisKeyEditorPane from "./RedisKeyEditorPane.vue";
import RedisKeyTreeNode from "./RedisKeyTreeNode.vue";

const props = defineProps<{
  connection: DesktopDbConnection;
  api: DbStudioApi;
  tabMode: RedisWorkspaceTabMode;
  canQuery: boolean;
  canWrite: boolean;
  runConfirmedWrite: <T>(options: {
    title: string;
    operationKindLabel: string;
    previewText: string;
    attempt: (confirmWrite?: boolean) => Promise<T>;
  }) => Promise<{ confirmed: true; value: T } | { confirmed: false }>;
}>();

const emit = defineEmits<{
  "update:tab-mode": [mode: RedisWorkspaceTabMode];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const patternDraft = ref("*");
const appliedPattern = ref("*");
const cursor = ref("0");
const serverInfoSummary = ref<string | null>(null);
const dbSize = ref<number | null>(null);
const scannedKeys = ref<DesktopRedisKeyItem[]>([]);
const scanBusy = ref(false);

const displayMode = ref<RedisKeyDisplayMode>("tree");
const expandedFolders = reactive<Record<string, boolean>>({});

const selectedKey = ref<string | null>(null);
const keyDetail = ref<DesktopRedisKeyValue | null>(null);
const keyLoading = ref(false);
const keySaving = ref(false);

const createModalOpen = ref(false);

const consoleHistory = ref<RedisConsoleHistoryItem[]>([]);
const consoleBusy = ref(false);
let consoleSeq = 0;

const keyTree = computed(() => buildRedisKeyTree(scannedKeys.value, ":"));
const hasMoreCursor = computed(() => cursor.value !== "0" && cursor.value !== "");

async function scanKeys(reset: boolean): Promise<void> {
  if (scanBusy.value) return;
  scanBusy.value = true;
  try {
    const nextCursor = reset ? "0" : cursor.value;
    const pattern = appliedPattern.value.trim() || "*";
    const res = await props.api.redisKeys(props.connection.id, {
      cursor: nextCursor,
      pattern,
      count: 200,
    });
    cursor.value = res.cursor;
    serverInfoSummary.value = res.serverInfoSummary;
    dbSize.value = res.dbSize;

    if (reset) {
      scannedKeys.value = res.items;
    } else {
      const existing = new Map(scannedKeys.value.map((item) => [item.key, item]));
      for (const item of res.items) {
        existing.set(item.key, item);
      }
      scannedKeys.value = Array.from(existing.values());
    }
  } catch (error) {
    emit("notify", extractErrorMessage(error, t("执行 Redis SCAN 扫描键列表失败")), "error");
  } finally {
    scanBusy.value = false;
  }
}

async function selectAndLoadKey(key: string): Promise<void> {
  selectedKey.value = key;
  keyLoading.value = true;
  try {
    keyDetail.value = await props.api.redisGetKey(props.connection.id, key);
  } catch (error) {
    keyDetail.value = null;
    emit(
      "notify",
      extractErrorMessage(error, t(`读取 Redis 键 ${key} 失败`, `Could not read key ${key}`)),
      "error",
    );
  } finally {
    keyLoading.value = false;
  }
}

function submitPatternSearch(): void {
  appliedPattern.value = patternDraft.value.trim() || "*";
  void scanKeys(true);
}

function clearPatternSearch(): void {
  patternDraft.value = "*";
  appliedPattern.value = "*";
  void scanKeys(true);
}

function toggleFolder(prefix: string): void {
  const current = expandedFolders[prefix];
  const depth = prefix.split(":").length - 1;
  const currentlyOpen = current !== undefined ? current : depth < 1;
  expandedFolders[prefix] = !currentlyOpen;
}

async function handleSaveKey(
  input: DesktopRedisSaveKeyInput,
  fromCreateModal = false,
): Promise<void> {
  if (keySaving.value) return;
  keySaving.value = true;
  try {
    const preview = JSON.stringify(
      {
        key: input.key,
        keyType: input.keyType,
        ttlSeconds: input.ttlSeconds ?? -1,
        ...(input.keyType === "string"
          ? { stringValuePreview: (input.stringValue ?? "").slice(0, 300) }
          : { entriesCount: input.entries?.length ?? 0 }),
      },
      null,
      2,
    );
    const outcome = await props.runConfirmedWrite({
      title: fromCreateModal ? t("确认新建 Redis 键") : t("确认保存 Redis 键值与 TTL"),
      operationKindLabel: `REDIS PUT (${input.keyType.toUpperCase()})`,
      previewText: preview,
      attempt: (confirmWrite) =>
        props.api.redisSaveKey(props.connection.id, {
          ...input,
          ...(confirmWrite ? { confirmWrite: true } : {}),
        }),
    });
    if (!outcome.confirmed) return;

    if (fromCreateModal) {
      createModalOpen.value = false;
    }
    emit("notify", t(`已保存 Redis 键 ${input.key}`, `Saved key ${input.key}`));
    await scanKeys(true);
    await selectAndLoadKey(input.key);
  } catch (error) {
    emit(
      "notify",
      extractErrorMessage(
        error,
        t(`保存 Redis 键 ${input.key} 失败`, `Could not save key ${input.key}`),
      ),
      "error",
    );
  } finally {
    keySaving.value = false;
  }
}

async function handleDeleteKey(key: string): Promise<void> {
  if (keySaving.value) return;
  keySaving.value = true;
  try {
    const outcome = await props.runConfirmedWrite({
      title: t("确认删除 Redis 键"),
      operationKindLabel: "REDIS DEL",
      previewText: `DEL ${key}`,
      attempt: (confirmWrite) =>
        props.api.redisDeleteKey(props.connection.id, {
          key,
          ...(confirmWrite ? { confirmWrite: true } : {}),
        }),
    });
    if (!outcome.confirmed) return;

    emit(
      "notify",
      outcome.value.deleted
        ? t(`已删除键 ${key}`, `Deleted key ${key}`)
        : t(`键 ${key} 已不存在`, `Key ${key} no longer exists`),
    );
    if (selectedKey.value === key) {
      selectedKey.value = null;
      keyDetail.value = null;
    }
    await scanKeys(true);
  } catch (error) {
    emit(
      "notify",
      extractErrorMessage(error, t(`删除 Redis 键 ${key} 失败`, `Could not delete key ${key}`)),
      "error",
    );
  } finally {
    keySaving.value = false;
  }
}

async function handleExecuteConsoleCommand(commandLine: string): Promise<void> {
  if (consoleBusy.value) return;
  consoleBusy.value = true;
  const started = performance.now();
  try {
    const outcome = await props.runConfirmedWrite({
      title: t("确认执行 Redis 写入命令"),
      operationKindLabel: "REDIS COMMAND",
      previewText: commandLine,
      attempt: (confirmWrite) =>
        props.api.redisCommand(props.connection.id, {
          commandLine,
          ...(confirmWrite ? { confirmWrite: true } : {}),
        }),
    });
    if (!outcome.confirmed) return;

    consoleHistory.value.push({
      id: ++consoleSeq,
      commandLine,
      command: outcome.value.command,
      isWrite: outcome.value.isWrite,
      durationMs: outcome.value.durationMs,
      output: outcome.value.output,
      executedAt: formatDesktopTime(new Date()),
    });
  } catch (error) {
    const msg = extractErrorMessage(error, t("执行 Redis 命令失败"));
    consoleHistory.value.push({
      id: ++consoleSeq,
      commandLine,
      command: commandLine.split(/\s+/)[0]?.toUpperCase() ?? "ERR",
      isWrite: false,
      durationMs: Math.max(1, Math.round(performance.now() - started)),
      output: `(error) ${msg}`,
      isError: true,
      executedAt: formatDesktopTime(new Date()),
    });
    emit("notify", msg, "error");
  } finally {
    consoleBusy.value = false;
  }
}

async function reloadWorkspace(): Promise<void> {
  await scanKeys(true);
  if (selectedKey.value) {
    await selectAndLoadKey(selectedKey.value);
  }
}

defineExpose({ reloadWorkspace });

watch(
  () => props.connection.id,
  () => {
    selectedKey.value = null;
    keyDetail.value = null;
    cursor.value = "0";
    scannedKeys.value = [];
    consoleHistory.value = [];
    void scanKeys(true);
  },
);

onMounted(() => {
  void scanKeys(true);
});
</script>

<template>
  <section class="db-redis-workspace" data-testid="redis-workspace">
    <!-- 顶部 Redis 实例摘要条 -->
    <div class="db-redis-info-strip db-tabular">
      <div class="db-redis-info-left">
        <Server :size="14" class="db-muted-icon" />
        <strong>{{ connection.name }}</strong>
        <code class="db-mono">
          {{ connection.host }}:{{ connection.port ?? 6379 }} / db{{
            connection.redisDatabase ?? 0
          }}
        </code>
        <span v-if="serverInfoSummary" class="db-stat-chip">{{ serverInfoSummary }}</span>
        <span v-if="dbSize !== null" class="db-pill" data-tone="info"> DBSIZE {{ dbSize }} </span>
      </div>
    </div>

    <AppPageTransition :page-key="tabMode" direction="fade">
      <!-- 键值浏览主视图 -->
      <div v-if="tabMode === 'keys'" class="db-redis-split">
        <!-- 左侧 SCAN 游标键列表 / 命名空间树 -->
        <div class="db-redis-keys-pane">
          <div class="db-redis-keys-toolbar">
            <form role="search" class="db-composite-search" @submit.prevent="submitPatternSearch">
              <Search :size="14" class="db-search-icon" />
              <input
                v-model="patternDraft"
                type="search"
                class="db-composite-input db-mono"
                :placeholder="t('MATCH 模式（例如 user:*）')"
                :aria-label="t('Redis SCAN MATCH 模式')"
              />
              <button
                v-if="patternDraft !== '*'"
                type="button"
                class="db-mini-icon-btn"
                :aria-label="t('重置为 *')"
                @click="clearPatternSearch"
              >
                <X :size="14" />
              </button>
            </form>

            <div class="db-redis-keys-controls">
              <div class="db-segmented" role="group" :aria-label="t('键展示视图切换')">
                <button
                  type="button"
                  class="db-segment-btn"
                  :class="{ 'is-active': displayMode === 'tree' }"
                  :aria-description="t('按 : 分隔聚合为命名空间树')"
                  @click="displayMode = 'tree'"
                >
                  <FolderTree :size="14" />
                  <span>{{ t("树形") }}</span>
                </button>
                <button
                  type="button"
                  class="db-segment-btn"
                  :class="{ 'is-active': displayMode === 'list' }"
                  :aria-description="t('平铺键列表')"
                  @click="displayMode = 'list'"
                >
                  <List :size="14" />
                  <span>{{ t("列表") }}</span>
                </button>
              </div>

              <div class="db-export-group">
                <button
                  type="button"
                  class="button db-toolbar-btn primary"
                  :disabled="connection.readOnly || !canWrite"
                  :aria-description="
                    connection.readOnly || !canWrite ? t('只读连接无法新建键') : t('新建 Redis 键')
                  "
                  data-testid="btn-redis-new-key"
                  @click="createModalOpen = true"
                >
                  <Plus :size="14" />
                  <span>{{ t("新建键") }}</span>
                </button>

                <button
                  type="button"
                  class="db-icon-btn"
                  :disabled="scanBusy"
                  :aria-label="t('从游标 0 重新扫描')"
                  @click="scanKeys(true)"
                >
                  <RefreshCw :size="14" :class="{ 'db-spin': scanBusy }" />
                </button>
              </div>
            </div>
          </div>

          <div class="db-redis-keys-scroll">
            <div v-if="scanBusy && scannedKeys.length === 0" class="db-tree-empty-hint">
              {{ t("正在执行 SCAN 游标扫描…") }}
            </div>
            <div v-else-if="scannedKeys.length === 0" class="db-tree-empty-hint">
              {{ t("当前匹配模式") }} <code>{{ appliedPattern }}</code> {{ t("下未扫描到键。") }}
              <template v-if="hasMoreCursor">{{ t("可点击下方“继续扫描”推进游标。") }}</template>
            </div>

            <template v-else-if="displayMode === 'tree'">
              <RedisKeyTreeNode
                v-for="node in keyTree"
                :key="node.id"
                :node="node"
                :depth="0"
                :selected-key="selectedKey"
                :expanded-folders="expandedFolders"
                @toggle-folder="toggleFolder"
                @select-key="selectAndLoadKey"
              />
            </template>

            <template v-else>
              <div
                v-for="item in scannedKeys"
                :key="item.key"
                class="db-redis-tree-row is-leaf"
                :class="{ 'is-active': selectedKey === item.key }"
                @click="selectAndLoadKey(item.key)"
              >
                <KeyRound :size="14" class="db-node-icon" />
                <span class="db-redis-node-name db-mono">{{ item.key }}</span>
                <span class="db-tag" data-tone="info">{{ item.keyType }}</span>
                <small class="db-redis-ttl-tag db-tabular">
                  {{ formatRedisTtl(item.ttlSeconds) }}
                </small>
              </div>
            </template>
          </div>

          <footer class="db-redis-keys-footer db-tabular">
            <span>
              {{ t("已扫描") }} {{ scannedKeys.length }} {{ t("个键") }}
              <template v-if="dbSize !== null"> / {{ dbSize }}</template>
            </span>
            <button
              v-if="hasMoreCursor"
              type="button"
              class="button db-toolbar-btn"
              :disabled="scanBusy"
              data-testid="btn-redis-load-more"
              @click="scanKeys(false)"
            >
              <span>{{
                scanBusy
                  ? t("扫描中…")
                  : t(`加载更多 (游标 ${cursor})`, `Load more (cursor ${cursor})`)
              }}</span>
            </button>
            <span v-else class="db-muted-text">{{ t("扫描完毕") }}</span>
          </footer>
        </div>

        <!-- 右侧单键详情与编辑器 -->
        <RedisKeyEditorPane
          :key-detail="keyDetail"
          :loading="keyLoading"
          :saving="keySaving"
          :read-only-connection="connection.readOnly"
          :can-write="canWrite"
          @reload="selectedKey && selectAndLoadKey(selectedKey)"
          @save="handleSaveKey($event, false)"
          @delete-key="handleDeleteKey"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />
      </div>

      <!-- Redis 命令控制台标签页 -->
      <RedisConsolePane
        v-else
        :history="consoleHistory"
        :busy="consoleBusy"
        :can-query="canQuery"
        :can-write="canWrite"
        :read-only-connection="connection.readOnly"
        @execute="handleExecuteConsoleCommand"
        @clear="consoleHistory = []"
      />
    </AppPageTransition>

    <RedisKeyCreateModal
      :open="createModalOpen"
      :busy="keySaving"
      @cancel="createModalOpen = false"
      @error="emit('notify', $event, 'warning')"
      @submit="handleSaveKey($event, true)"
    />
  </section>
</template>
