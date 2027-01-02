<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { ClipboardList, FileDiff, CodeXml, LocateFixed, Copy } from "lucide-vue-next";
import type { CoalescedSessionBlock } from "../definitions/types";
import { sessionArtifacts, type SessionArtifact } from "../helpers/sessionArtifacts";
import WorkspaceDelivery from "./WorkspaceDelivery.vue";
import type { DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import ArtifactReview from "./ArtifactReview.vue";
import AgentCode from "./AgentCode.vue";
import InlinePatch from "./InlinePatch.vue";
const props = defineProps<{
  reviewApi?: DesktopDevWorkbench;
  blocks: CoalescedSessionBlock[];
  sessionId: string;
  draft: string;
  canReview: boolean;
  running: boolean;
  api?: DesktopDevWorkbench;
  workspaceId?: string;
}>();
const emit = defineEmits<{
  feedback: [draft: string];
  editor: [path: string];
  locate: [sequence: number];
  copy: [content: string];
}>();
const icons = { 计划: ClipboardList, 代码: CodeXml, 差异: FileDiff };
const query = ref("");
const kind = ref<SessionArtifact["kind"] | "">("");
const limit = ref(30);
const opened = ref("");
const artifacts = computed(() => sessionArtifacts(props.blocks));
const reviewing = ref("");
const reviewItem = computed(() => artifacts.value.find((item) => item.id === reviewing.value));
const comparison = computed(() =>
  artifacts.value.filter(
    (item) => item.kind === reviewItem.value?.kind && item.id !== reviewing.value,
  ),
);
const turn = computed(
  () =>
    props.blocks
      .slice()
      .reverse()
      .find(
        (block) => block.kind === "user" && block.startSequence < (reviewItem.value?.sequence ?? 0),
      )?.startSequence,
);
watch(
  () => props.running,
  (running) => {
    if (running) reviewing.value = "";
  },
);
const matches = computed(() => {
  const word = query.value.trim().toLocaleLowerCase();
  return artifacts.value.filter(
    (item) =>
      (!kind.value || item.kind === kind.value) &&
      (!word ||
        item.name.toLocaleLowerCase().includes(word) ||
        item.content.toLocaleLowerCase().includes(word)),
  );
});
const visible = computed(() => matches.value.slice(0, limit.value));
watch([query, kind], () => {
  limit.value = 30;
  opened.value = "";
});
</script>
<template>
  <section class="dw-artifacts" aria-label="会话产物">
    <WorkspaceDelivery
      v-if="api && workspaceId"
      :key="workspaceId"
      :api="api"
      :workspace-id="workspaceId"
      @editor="emit('editor', $event)"
    />
    <div class="dw-artifact-filters">
      <input
        v-model="query"
        type="search"
        aria-label="搜索产物内容"
        placeholder="搜索名称或内容"
        maxlength="256"
      />
      <select v-model="kind" aria-label="产物类型">
        <option value="">全部</option>
        <option v-for="(_, name) in icons" :key="name" :value="name">{{ name }}</option>
      </select>
    </div>
    <p class="dw-artifact-hint" role="status">当前会话 · {{ matches.length }} 项 · 按消息倒序</p>
    <div class="dw-artifact-list">
      <div v-if="!visible.length" class="dw-pane-empty">
        {{ artifacts.length ? "没有匹配的产物" : "对话中的计划、代码块和文件差异会显示在这里" }}
      </div>
      <article v-for="item in visible" :key="item.id" class="dw-tool-card">
        <button
          type="button"
          class="dw-tool-head"
          :aria-expanded="opened === item.id"
          @click="opened = opened === item.id ? '' : item.id"
        >
          <component :is="icons[item.kind]" :size="14" />
          <strong class="dw-truncate">{{ item.name }}</strong>
          <span class="dw-spacer" /><span class="dw-seq-meta">#{{ item.sequence }}</span>
        </button>
        <template v-if="opened === item.id">
          <div class="dw-artifact-actions">
            <button
              v-if="item.content"
              type="button"
              class="button"
              data-testid="review-artifact"
              :disabled="running"
              @click="reviewing = item.id"
            >
              审阅与导出
            </button>
            <button type="button" class="button" @click="emit('locate', item.sequence)">
              <LocateFixed :size="14" />定位消息
            </button>
            <button
              v-if="item.kind !== '代码' && item.content"
              type="button"
              class="button"
              @click="emit('copy', item.content)"
            >
              <Copy :size="14" />{{ item.truncated ? "复制片段" : "复制内容" }}
            </button>
          </div>
          <InlinePatch
            v-if="item.kind === '差异'"
            :path="item.name"
            :source="item.content"
            :kind="item.change"
            :truncated="item.truncated"
          />
          <AgentCode
            v-else-if="item.kind === '代码'"
            :language="item.language"
            :code="item.content"
            @copy-code="emit('copy', $event)"
          />
          <template v-else>
            <span v-if="item.truncated" class="dw-field-hint">仅展示部分计划</span>
            <pre class="dw-tool-output">{{ item.content }}</pre>
          </template>
        </template>
      </article>
      <button
        v-if="matches.length > visible.length"
        type="button"
        class="button"
        @click="limit += 30"
      >
        显示更多产物
      </button>
    </div>
    <ArtifactReview
      :review-api="reviewApi"
      v-if="reviewItem && !running"
      :key="reviewItem.id"
      :session-id="sessionId"
      :turn="turn"
      :item="reviewItem"
      :others="comparison"
      :can-review="canReview"
      :draft="draft"
      @cancel="reviewing = ''"
      @feedback="
        emit('feedback', $event);
        reviewing = '';
      "
    />
  </section>
</template>
