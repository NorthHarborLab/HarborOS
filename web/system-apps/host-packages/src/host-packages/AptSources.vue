<script setup lang="ts">
import type { DesktopAptSource, DesktopAptSourceChange } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { computed, nextTick, onMounted, ref, watch } from "vue";
import { aptSourceColumns } from "./columns";
import { formatPackageErrorMessage, isConflictError, isUserCancelledError } from "./helpers";

const props = defineProps<{
  load: () => Promise<DesktopAptSource[]>;
  save: (change: DesktopAptSourceChange) => Promise<void>;
  manage: boolean;
  blocked: boolean;
}>();
const emit = defineEmits<{ notify: [message: string, kind?: "success" | "error"] }>();
type Action = DesktopAptSourceChange["action"];
const labels = { add: "添加", edit: "编辑", enable: "启用", disable: "停用", delete: "删除" };
const open = ref(false);
const busy = ref(false);
const action = ref<Action>("add");
const target = ref<DesktopAptSource>();
const draft = ref(initial());
const errorText = ref("");
const editing = computed(() => action.value === "add" || action.value === "edit");
const legacy = computed(() => target.value?.file.endsWith(".list"));
const blocked = computed(() => props.blocked || !props.manage || busy.value);
const [SourcesGrid, gridApi] = useVbenVxeGrid<DesktopAptSource>({
  persistenceKey: "host-packages-sources-grid",
  permissionResource: "host.package.source",
  dataRefreshBlocked: () => open.value,
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    columns: aptSourceColumns(),
    height: "100%",
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          try {
            const result = await props.load();
            return { result, page: { total: result.length } };
          } catch (error) {
            emit("notify", formatPackageErrorMessage(error, "读取软件源失败"), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

async function refresh() {
  await nextTick();
  if (gridApi.isMounted) await gridApi.query();
}

function initial(row?: DesktopAptSource) {
  return {
    uri: row?.uri ?? "",
    suites: row?.suites ?? "",
    components: row?.components ?? "",
    types: row?.types ?? "deb",
    signedBy: row?.signedBy ?? "",
  };
}
function reset() {
  draft.value = initial(target.value);
  errorText.value = "";
}
function begin(mode: Action, row?: DesktopAptSource) {
  if (blocked.value || row?.editable === false) return;
  action.value = mode;
  target.value = row;
  reset();
  open.value = true;
}
function close() {
  if (!busy.value) open.value = false;
}

function change(): DesktopAptSourceChange {
  const { uri, suites, components, types, signedBy } = draft.value;
  const values = { uri: uri.trim(), suites: suites.trim(), components: components.trim() };
  if (editing.value) {
    if (!/^https?:\/\/[^\s@?#]+$/.test(values.uri))
      throw new Error("请输入不含凭据和查询参数的 HTTP(S) 地址");
    if (!values.suites || (legacy.value && /\s/.test(values.suites)))
      throw new Error("请填写发行套件，传统 .list 源仅支持一个套件");
    if ((values.suites === "./") !== !values.components)
      throw new Error("请填写组件。平铺仓库使用 ./ 作为套件并留空组件");
  }
  if (action.value === "add") return { action: "add", ...values, types, signedBy: signedBy.trim() };
  if (!target.value) throw new Error("请刷新后重新选择软件源");
  const { id, revision } = target.value;
  return action.value === "edit"
    ? { action: "edit", id, revision, ...values }
    : { action: action.value, id, revision };
}

async function confirm() {
  if (blocked.value || !open.value) return;
  busy.value = true;
  errorText.value = "";
  try {
    await props.save(change());
    open.value = false;
    emit("notify", "软件源已" + labels[action.value] + "，请点击“刷新软件源”更新索引");
    await refresh();
  } catch (error) {
    if (isUserCancelledError(error)) return;
    const message = error instanceof Error && error.message ? error.message : "软件源保存失败";
    if (isConflictError(error)) {
      open.value = false;
      emit("notify", message, "error");
      await refresh();
    } else {
      errorText.value = message;
    }
  } finally {
    busy.value = false;
  }
}
watch(
  () => props.manage,
  (allowed) => {
    if (!allowed) open.value = false;
  },
);
onMounted(refresh);
defineExpose({ refresh, add: () => begin("add") });
</script>

<template>
  <div class="hp-grid-wrap" aria-label="APT 软件源列表">
    <SourcesGrid>
      <template #enabled="{ row }">
        <span class="hp-status-pill" :data-tone="row.enabled ? 'success' : 'warning'">{{
          row.enabled ? "已启用" : "已停用"
        }}</span>
      </template>
      <template #actions="{ row }">
        <div v-if="manage && row.editable" class="table-row-actions">
          <button
            type="button"
            class="table-row-action"
            :disabled="blocked"
            @click="begin('edit', row)"
          >
            编辑
          </button>
          <button
            type="button"
            class="table-row-action"
            :disabled="blocked"
            @click="begin(row.enabled ? 'disable' : 'enable', row)"
          >
            {{ row.enabled ? "停用" : "启用" }}
          </button>
          <button
            type="button"
            class="table-row-action"
            data-danger="true"
            :disabled="blocked"
            @click="begin('delete', row)"
          >
            删除
          </button>
        </div>
        <span v-else class="hp-muted">只读</span>
      </template>
    </SourcesGrid>
    <FormModal
      :open="open"
      :title="labels[action] + '软件源'"
      :busy="busy"
      :maximizable="false"
      :show-reset="editing"
      :confirm-text="editing ? '保存' : '确认' + labels[action]"
      :confirm-disabled="blocked"
      :initial-focus="editing ? 'field' : 'cancel'"
      @reset="reset"
      @cancel="close"
      @confirm="confirm"
    >
      <div class="hp-source-form">
        <template v-if="editing">
          <label v-if="action === 'add'"
            >类型
            <select v-model="draft.types" :disabled="busy">
              <option value="deb">二进制包 (deb)</option>
              <option value="deb-src">源码包 (deb-src)</option>
              <option value="deb deb-src">二进制包和源码包</option>
            </select>
          </label>
          <label
            >软件源地址
            <input
              v-model="draft.uri"
              :disabled="busy"
              type="url"
              required
              maxlength="512"
              placeholder="https://deb.debian.org/debian"
            />
          </label>
          <label
            >发行套件
            <input
              v-model="draft.suites"
              :disabled="busy"
              required
              maxlength="256"
              :placeholder="legacy ? 'stable' : 'stable stable-updates（空格分隔）'"
            />
          </label>
          <label
            >组件
            <input
              v-model="draft.components"
              :disabled="busy"
              maxlength="256"
              placeholder="main contrib non-free-firmware"
            />
          </label>
          <label v-if="action === 'add'"
            >签名密钥环（可选）
            <input
              v-model="draft.signedBy"
              :disabled="busy"
              maxlength="256"
              placeholder="/usr/share/keyrings/debian-archive-keyring.gpg"
            />
          </label>
          <span v-if="action === 'add'" class="hp-muted"
            >仅添加可信来源。留空使用系统信任的密钥，也可指定 /etc/apt/keyrings 或
            /usr/share/keyrings 下已有的 .gpg 或 .asc 文件。</span
          >
          <span v-else class="hp-muted"
            >保留原始类型、架构限制和签名配置。请确认新地址与现有密钥匹配。</span
          >
        </template>
        <template v-else-if="target">
          <strong class="hp-break">{{ target.uri }}</strong>
          <span class="hp-break"
            >{{ target.types }} · {{ target.suites }} {{ target.components }}</span
          >
          <span class="hp-muted hp-break">{{ target.file }}</span>
          <span v-if="action === 'delete'"
            >删除后无法撤销，已安装的软件包会保留。若只想暂停更新，可以选择停用。</span
          >
          <span v-else>{{
            action === "disable"
              ? "停用后将不再从此源获取更新。"
              : "启用前请确认此源及其签名密钥可信。"
          }}</span>
        </template>
        <div v-if="errorText" class="hp-alert-banner danger" role="alert">{{ errorText }}</div>
      </div>
    </FormModal>
  </div>
</template>

<style scoped>
.hp-source-form,
.hp-source-form label {
  display: grid;
  gap: 12px;
  min-width: 0;
  overflow-wrap: anywhere;
}
.hp-source-form label {
  gap: 5px;
}
.hp-source-form input,
.hp-source-form select {
  width: 100%;
  min-width: 0;
  height: 32px;
  padding: 0 9px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border);
  border-radius: 4px;
}
</style>
