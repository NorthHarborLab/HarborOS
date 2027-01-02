<script setup lang="ts">
import type {
  DesktopDevEngineKind,
  DesktopDevKnowledgeItem,
  DesktopDevKnowledgeSnapshot,
  DesktopDevKnowledgeCommand,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, onBeforeUnmount, ref, shallowRef, watch } from "vue";
import { useValidationFeedback, agentFeedback, tFeedback } from "../agentFeedback";
import {
  findKnowledge,
  knowledgeSize,
  selectionIssue,
  type DraftKnowledge,
} from "../helpers/knowledge";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "projectKnowledge">;
  workspaceId: string;
  projectId: string;
  engine: DesktopDevEngineKind;
  model?: string;
  modelName?: string;
  other: number;
  locked: boolean;
  existing?: DraftKnowledge;
}>();
const emit = defineEmits<{
  cancel: [];
  invalidate: [];
  confirm: [value: DraftKnowledge | undefined];
}>();
const snapshot = shallowRef<DesktopDevKnowledgeSnapshot>();
const view = ref<"browse" | "edit" | "delete" | "review">("browse");
const pending = ref(false);
const error = ref("");
watch(error, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
const query = ref("");
const kind = ref("");
const ids = ref<string[]>([]);
const draft = ref<DesktopDevKnowledgeItem>({
  id: "",
  kind: "rule",
  title: "",
  text: "",
  pinned: false,
});
const visible = computed(() => findKnowledge(snapshot.value?.items ?? [], query.value, kind.value));
const selected = computed(
  () => snapshot.value?.items.filter((item) => ids.value.includes(item.id)) ?? [],
);
const issue = computed(() => selectionIssue(selected.value, props.other));
const blocked = computed(() => {
  if (!snapshot.value || pending.value || props.locked) return true;
  if (view.value === "edit") return !draft.value.title.trim() || !draft.value.text.trim();
  if (view.value === "delete") return false;
  return !!issue.value || (selected.value.length ? !props.model : !props.existing);
});
const label = computed(() =>
  view.value === "edit"
    ? "保存"
    : view.value === "delete"
      ? "确认删除"
      : view.value === "review"
        ? "加入本轮"
        : selected.value.length
          ? "核对内容"
          : "移除本轮知识",
);
let disposed = false;
onBeforeUnmount(() => {
  disposed = true;
});
function browse() {
  view.value = "browse";
  error.value = "";
}
function edit(item?: DesktopDevKnowledgeItem, remove = false) {
  draft.value = item
    ? { ...item }
    : {
        id: "",
        kind: kind.value === "memory" ? "memory" : "rule",
        title: "",
        text: "",
        pinned: false,
      };
  error.value = "";
  view.value = remove ? "delete" : "edit";
}
function pinned() {
  ids.value = snapshot.value?.items.filter((item) => item.pinned).map((item) => item.id) ?? [];
}
async function change(command: DesktopDevKnowledgeCommand) {
  if (pending.value) return;
  pending.value = true;
  error.value = "";
  try {
    const result = await props.api.projectKnowledge(props.workspaceId, props.projectId, command);
    if (disposed) return;
    const previous = snapshot.value;
    snapshot.value = result;
    browse();
    if (command.action === "read") {
      if (props.existing?.selection.revision === result.revision)
        ids.value = [...props.existing.selection.ids];
      else {
        if (props.existing) {
          emit("invalidate");
          error.value = "版本已变化，已移除原引用。请重新核对。";
        }
        pinned();
      }
    } else {
      emit("invalidate");
      query.value = "";
      kind.value = "";
      ids.value = result.items
        .filter(
          (item) =>
            ids.value.includes(item.id) ||
            (item.pinned && !previous?.items.some((old) => old.id === item.id && old.pinned)),
        )
        .map((item) => item.id);
    }
  } catch {
    if (disposed) return;
    if (command.action === "read") {
      snapshot.value = undefined;
      ids.value = [];
    }
    emit("invalidate");
    error.value = "操作失败，请检查权限、版本和容量。重新读取将放弃未保存的编辑。";
  } finally {
    pending.value = false;
  }
}
function submit() {
  const data = snapshot.value;
  if (!data || blocked.value) return;
  if (view.value === "edit") {
    const { id, ...content } = draft.value;
    void change({
      action: "save",
      revision: data.revision,
      item: id ? { ...content, id } : content,
    });
    return;
  }
  if (view.value === "delete") {
    void change({ action: "delete", revision: data.revision, id: draft.value.id });
    return;
  }
  if (!selected.value.length) {
    emit("confirm", undefined);
    return;
  }
  if (view.value !== "review") {
    view.value = "review";
    return;
  }
  if (props.model)
    emit("confirm", {
      selection: {
        projectId: data.projectId,
        revision: data.revision,
        engine: props.engine,
        model: props.model,
        ids: selected.value.map((item) => item.id),
      },
      items: selected.value,
    });
}
void change({ action: "read" });
useValidationFeedback(issue);
</script>

<template>
  <FormModal
    :open="true"
    :title="
      view === 'review'
        ? '核对本轮项目知识'
        : view === 'delete'
          ? '删除项目知识'
          : view === 'edit'
            ? draft.id
              ? '编辑项目知识'
              : '新增项目知识'
            : '项目知识'
    "
    :busy="pending"
    :confirm-disabled="blocked"
    :confirm-text="label"
    :show-reset="false"
    @confirm="submit"
    @cancel="emit('cancel')"
  >
    <div class="dw-single-form-stack knowledge" data-testid="knowledge-panel">
      <div v-if="error" class="actions">
        <button class="button" type="button" @click="change({ action: 'read' })">
          {{ tFeedback("reloadLabel") }}
        </button>
      </div>
      <template v-if="snapshot">
        <div v-if="view !== 'browse'" class="actions">
          <button type="button" class="button" :disabled="pending" @click="browse">返回列表</button>
        </div>
        <template v-if="view === 'edit'">
          <label class="dw-field"
            >类别<select v-model="draft.kind" aria-label="知识类别">
              <option value="rule">项目规则</option>
              <option value="memory">项目记忆</option>
            </select></label
          >
          <label class="dw-field"
            >标题<input v-model="draft.title" aria-label="知识标题" maxlength="80"
          /></label>
          <label class="dw-field"
            >正文 · {{ draft.text.length }} / 8000<textarea
              v-model="draft.text"
              aria-label="知识正文"
              rows="7"
              maxlength="8000"
            />
          </label>
          <label class="check"
            ><input type="checkbox" v-model="draft.pinned" />固定，每次打开时预选</label
          >
          <p>
            项目最多 64 条、128000 字符，固定最多 16 条、32000
            字符。保存会清除已确认的引用。请勿填写密钥或凭据。
          </p>
        </template>
        <template v-else-if="view === 'delete'">
          <p>将从本项目所有工作区删除「{{ draft.title }}」。已发送的内容仍可能保留在模型历史中。</p>
          <p class="body">{{ draft.text }}</p>
        </template>
        <template v-else>
          <template v-if="view === 'browse'">
            <p class="dw-modal-lead">
              本项目私有 · {{ snapshot.items.length }} / 64 条 · 版本
              {{ snapshot.revision }}。固定条目只会预选，每轮发送前需确认。
            </p>
            <div class="actions">
              <input
                v-model="query"
                type="search"
                aria-label="检索项目知识"
                placeholder="搜标题或正文，空格分词"
                maxlength="160"
              />
              <select v-model="kind" aria-label="筛选知识类别">
                <option value="">全部</option>
                <option value="rule">项目规则</option>
                <option value="memory">项目记忆</option>
              </select>
              <button
                type="button"
                class="button"
                data-testid="new-knowledge"
                :disabled="snapshot.items.length >= 64"
                @click="edit()"
              >
                新增
              </button>
            </div>
            <div class="actions">
              <button type="button" class="button" @click="pinned">仅选固定</button>
              <button type="button" class="button" @click="ids = []">清空选择</button>
              <span
                >已选 {{ selected.length }} / 16 条 · 合计 {{ knowledgeSize(selected) + other }} /
                32000 字符</span
              >
            </div>
            <p v-if="!visible.length">
              {{
                snapshot.items.length
                  ? "未找到匹配的知识"
                  : "还没有知识。可以新增编码规则或记录项目决定。"
              }}
            </p>
            <article v-for="item in visible" :key="item.id">
              <div class="actions">
                <label class="check"
                  ><input
                    v-model="ids"
                    type="checkbox"
                    :value="item.id"
                    :aria-label="item.title"
                  />{{ item.kind === "rule" ? "规则" : "记忆"
                  }}{{ item.pinned ? " · 固定" : "" }}</label
                >
                <button type="button" class="button" @click="edit(item)">编辑</button>
                <button type="button" class="button" @click="edit(item, true)">删除</button>
              </div>
              <details>
                <summary>{{ item.title }}</summary>
                <p class="body">{{ item.text }}</p>
              </details>
            </article>
            <p v-if="!model">选择可用模型后才能加入本轮。</p>
          </template>
          <template v-else>
            <p>
              发送给 {{ engine }} ·
              {{
                modelName || model
              }}。知识会随本轮消息发送给模型，可能保留在会话历史或出现在回复中。请核对以下全文。
            </p>
            <article v-for="item in selected" :key="item.id">
              <strong
                >{{ item.kind === "rule" ? "用户确认的项目规则" : "项目记忆（仅作参考）" }} ·
                {{ item.title }}</strong
              >
              <p class="body">{{ item.text }}</p>
            </article>
          </template>
        </template>
      </template>
      <p v-else-if="pending" role="status">读取项目知识…</p>
    </div>
  </FormModal>
</template>
<style scoped>
.knowledge {
  overflow-wrap: anywhere;
  min-width: 0;
  color: var(--text);
}
.knowledge p {
  margin: 0;
}
.actions,
.check {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
}
.actions input[type="search"] {
  flex: 1;
  min-width: 135px;
}
.actions input[type="search"],
.actions select,
.dw-field textarea {
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  padding: 6px;
  color: var(--text);
  font: inherit;
}
.dw-field textarea {
  resize: vertical;
}
article {
  display: grid;
  gap: 8px;
  padding: 10px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface-muted);
}
summary {
  cursor: pointer;
}
.body {
  white-space: pre-wrap;
  line-height: 1.6;
}
</style>
