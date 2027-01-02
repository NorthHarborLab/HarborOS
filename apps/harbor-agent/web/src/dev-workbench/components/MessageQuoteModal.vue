<script setup lang="ts">
import { useHandoff, type HandoffSource, type Handoff } from "../useHandoff";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type {
  DesktopDevEngineKind,
  DesktopDevQuotePreview,
  DesktopDevSession,
} from "@mistyberry/desktop-sdk";
import { computed, ref, shallowRef, watch } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatEngineLabel } from "../definitions/constants";
import { formatErrorMessage } from "../helpers/validationAndState";
import { coalesceSessionBlocks } from "../helpers/sessionEvents";
import type { CoalescedSessionBlock } from "../definitions/types";
import {
  originalRange,
  quoteLabel,
  quoteSize,
  type DraftQuote,
  type QuoteApi,
} from "../helpers/messageQuotes";

const props = defineProps<{
  api: QuoteApi;
  workspaceId: string;
  sessions: DesktopDevSession[];
  destination?: DesktopDevEngineKind;
  sharing?: boolean;
  existing: DraftQuote[];
  sourceSize?: number;
  preferred?: string;
  handoff?: HandoffSource;
}>();
const emit = defineEmits<{
  cancel: [];
  selectExcerpt: [item: DesktopDevQuotePreview];
  confirm: [item: DraftQuote];
  handoff: [item: Handoff];
}>();
const sameSession = ref(false);
const instruction = ref("");
const pending = ref(false);
const problem = ref("");
const expectedSequence = ref(0);
const receiver = useHandoff(() => props.handoff);
const { engine, model, catalog, target } = receiver;
const search = ref("");
const choices = computed(() =>
  props.sessions.filter(
    (item) =>
      item.workspaceId === props.workspaceId &&
      item.title.toLowerCase().includes(search.value.trim().toLowerCase()),
  ),
);
const selected = ref(props.preferred ?? "");
const source = computed(() => choices.value.find((item) => item.id === selected.value));
const messages = shallowRef<CoalescedSessionBlock[]>([]);
const current = ref("");
const block = computed(() => messages.value.find((item) => item.id === current.value));
const selection = ref({ offset: 0, length: 0 });
const preview = shallowRef<DesktopDevQuotePreview>();
const loading = ref(false);
const issue = ref("");
const previewError = ref("");
watch(issue, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
watch(previewError, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
watch(problem, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
watch(
  () => receiver.issue.value,
  (val) => {
    if (val) void agentFeedback.tip.error(val);
  },
);
const fetching = ref(false);
const reload = ref(0);
function reset() {
  sameSession.value = false;
  instruction.value = "";
  problem.value = "";
  receiver.reset();
  selected.value = props.preferred ?? "";
  search.value = "";
  reload.value++;
}
watch(
  [() => source.value?.id, reload],
  async ([id], _, cleanup) => {
    let live = true;
    cleanup(() => {
      live = false;
    });
    messages.value = [];
    current.value = "";
    loading.value = !!id;
    issue.value = "";
    if (!id) return;
    try {
      const detail = await props.api.sessionDetail(id);
      if (!live) return;
      if (detail.session.id !== id || detail.session.workspaceId !== props.workspaceId)
        throw new Error("来源会话已改变");
      messages.value = coalesceSessionBlocks(detail.events)
        .filter(
          (item) => (item.kind === "user" || item.kind === "assistant") && item.content.trim(),
        )
        .reverse();
      if (props.handoff) {
        if (detail.session.engine !== props.handoff.session.engine)
          throw new Error("当前引擎已变化，请刷新会话");
        expectedSequence.value = detail.latestSequence;
        const chosen = messages.value.find(
          (item) => item.kind === "assistant" && item.startSequence === props.handoff?.sequence,
        );
        if (!chosen) throw new Error("来源回复已变化，请重新打开");
        current.value = chosen.id;
      }
      if (!messages.value.length) issue.value = "暂时没有可引用的用户消息或助手回复";
    } catch (error) {
      if (live) issue.value = formatErrorMessage(error, "无法读取来源会话");
    } finally {
      if (live) loading.value = false;
    }
  },
  { immediate: true, flush: "sync" },
);
watch(
  block,
  (item) => {
    selection.value = { offset: 0, length: item?.content.length ?? 0 };
  },
  { flush: "sync" },
);
function selectText(event: Event) {
  const input = event.target as HTMLTextAreaElement;
  if (!block.value) return;
  const next = originalRange(block.value.content, input.selectionStart, input.selectionEnd);
  if (next.offset !== selection.value.offset || next.length !== selection.value.length)
    selection.value = next;
}
watch(
  [block, selection],
  ([item, range], _, cleanup) => {
    preview.value = undefined;
    fetching.value = false;
    previewError.value = "";
    if (!item || !source.value) return;
    const sessionId = source.value.id;
    if (range.length > 16000 || !range.length) {
      previewError.value = "请在原文中选取 1 至 16000 个字符";
      return;
    }
    if (range.length + quoteSize(props.existing) + (props.sourceSize ?? 0) > 32000) {
      previewError.value = "引用合计超过 32000 个字符，请缩小范围";
      return;
    }
    let live = true;
    fetching.value = true;
    const timer = setTimeout(async () => {
      try {
        const data = await props.api.previewQuote(props.workspaceId, {
          sessionId,
          startSequence: item.startSequence,
          endSequence: item.endSequence,
          ...range,
        });
        if (!live) return;
        if (
          data.reference.sessionId !== sessionId ||
          data.reference.startSequence !== item.startSequence ||
          data.reference.endSequence !== item.endSequence ||
          data.reference.offset !== range.offset ||
          data.reference.length !== range.length ||
          data.content !== item.content.slice(range.offset, range.offset + range.length) ||
          data.role !== item.kind
        )
          throw new Error("来源发生变化，请重新选择消息");
        if (props.existing.some((entry) => entry.reference.revision === data.reference.revision))
          throw new Error("已添加过此片段");
        preview.value = data;
      } catch (error) {
        if (live) previewError.value = formatErrorMessage(error, "无法预览摘录");
      } finally {
        if (live) fetching.value = false;
      }
    }, 220);
    cleanup(() => {
      live = false;
      clearTimeout(timer);
    });
  },
  { flush: "sync" },
);
async function confirm() {
  const data = preview.value;
  if (!data || !source.value || fetching.value || props.existing.length >= 4) return;
  if (props.handoff) {
    if (
      !target.value ||
      data.role !== "assistant" ||
      pending.value ||
      data.reference.sessionId !== source.value.id
    )
      return;
    const handoff: Handoff = {
      reference: data.reference,
      destination: target.value.engine,
      target: target.value,
      label:
        formatEngineLabel(data.engine) +
        " · " +
        source.value.title +
        " · " +
        quoteLabel(data.reference),
    };
    if (!sameSession.value) {
      emit("handoff", handoff);
      return;
    }
    if (!props.handoff.submitSegment || !instruction.value.trim()) return;
    pending.value = true;
    problem.value = "";
    try {
      await props.handoff.submitSegment({
        ...handoff,
        prompt: instruction.value,
        sourceEngine: source.value.engine,
        expectedSequence: expectedSequence.value,
      });
      emit("cancel");
    } catch (error) {
      problem.value = formatErrorMessage(error, "切换未确认，请核对会话后重试");
    } finally {
      pending.value = false;
    }
    return;
  }
  if (props.sharing) {
    emit("selectExcerpt", data);
    return;
  }
  if (!props.destination) return;
  emit("confirm", {
    reference: data.reference,
    destination: props.destination,
    label: source.value.title + " · " + quoteLabel(data.reference),
  });
}
</script>
<template>
  <FormModal
    :open="true"
    :title="sharing ? '选择分享片段' : handoff ? '交接给其他引擎' : '引用对话'"
    :confirm-text="
      sharing
        ? '核对接收人'
        : handoff
          ? sameSession
            ? '切换并发送'
            : '放入新会话草稿'
          : '加入指令'
    "
    :busy="pending"
    busy-text="正在交接…"
    :confirm-disabled="
      (sameSession && !instruction.trim()) ||
      !preview ||
      fetching ||
      existing.length >= 4 ||
      (!!handoff && !target)
    "
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="confirm"
  >
    <div class="dw-single-form-stack">
      <template v-if="handoff">
        <p class="dw-modal-lead">
          仅交接回复 #{{ handoff.sequence }} 的预览文字。请检查隐私和密钥。附件及工具授权不会转移。
        </p>
        <label v-if="handoff.submitSegment" class="dw-field">
          <span class="dw-field-label">交接方式</span>
          <select v-model="sameSession" aria-label="交接方式" :disabled="pending">
            <option :value="false">新会话草稿</option>
            <option :value="true">在当前会话开启新段</option>
          </select>
        </label>
        <label class="dw-field"
          ><span class="dw-field-label">接收引擎</span>
          <select :disabled="pending" v-model="engine" aria-label="接收引擎">
            <option value="" disabled>选择其他引擎</option>
            <option v-for="kind in receiver.options.value" :key="kind" :value="kind">
              {{ formatEngineLabel(kind) }}
            </option>
          </select>
        </label>
        <div v-if="engine" class="dw-field">
          <button
            type="button"
            class="button"
            data-testid="handoff-refresh-catalog"
            :disabled="pending || receiver.loading.value"
            @click="receiver.refresh"
          >
            {{ receiver.loading.value ? "正在读取接收模型…" : "刷新目录" }}
          </button>
        </div>
        <div v-if="receiver.loading.value" role="status">正在读取接收模型…</div>
        <div v-if="receiver.issue.value">
          <button type="button" class="button" @click="receiver.refresh">
            {{ tFeedback("retryLabel") }}
          </button>
        </div>
        <label v-if="catalog" class="dw-field"
          ><span class="dw-field-label">接收模型</span>
          <select :disabled="pending" v-model="model" aria-label="接收模型">
            <option value="" disabled>选择模型</option>
            <option v-for="item in catalog.models" :key="item.id" :value="item.id">
              {{ item.name }}
            </option>
          </select>
        </label>
        <p v-if="target" class="dw-modal-lead" data-testid="handoff-target">
          {{ formatEngineLabel(target.engine) }} ·
          {{ catalog?.models.find((item) => item.id === model)?.name }} ·
          {{ engine === "custom" ? "使用场景凭据，发送可能计费" : "使用本机 CLI 账号" }}。{{
            sameSession ? "新段使用计划模式，保留时间线，开始独立上下文。" : "需手动发送。"
          }}
        </p>
      </template>
      <template v-else>
        <p v-if="sharing" class="dw-modal-lead">
          选中一段用户消息或助手回复，下一步核对接收人和有效期。请避开密钥和私人信息。
        </p>
        <p v-else-if="destination" class="dw-modal-lead">
          只会把预览中的片段交给
          {{ formatEngineLabel(destination) }}。请先检查隐私与密钥，加入后仍需手动发送。
        </p>
        <label class="dw-field"
          ><span class="dw-field-label">查找当前工作区的会话</span
          ><input v-model="search" type="search" placeholder="按标题筛选，包含归档"
        /></label>
        <label class="dw-field"
          ><span class="dw-field-label">来源会话</span>
          <select v-model="selected" aria-label="来源会话">
            <option value="">请选择会话</option>
            <option v-for="entry in choices" :key="entry.id" :value="entry.id">
              {{ entry.archived ? "[归档] " : "" }}{{ formatEngineLabel(entry.engine) }} ·
              {{ entry.title || entry.id }}
            </option>
          </select>
        </label>
        <label v-if="messages.length" class="dw-field"
          ><span class="dw-field-label">来源消息</span>
          <select v-model="current" aria-label="来源消息">
            <option value="">请选择消息</option>
            <option v-for="item in messages" :key="item.id" :value="item.id">
              #{{ item.startSequence }} {{ item.kind === "user" ? "用户" : "助手" }} ·
              {{ item.content.slice(0, 64) }}
            </option>
          </select>
        </label>
      </template>
      <label v-if="block" class="dw-field"
        ><span class="dw-field-label">选取片段，未选时引用整条消息</span>
        <textarea
          :key="block.id"
          readonly
          :rows="handoff ? 2 : 4"
          aria-label="摘录原文"
          class="dw-mono"
          :value="block.content"
          @select="selectText"
          @keyup="selectText"
          @mouseup="selectText"
        />
      </label>
      <div v-if="loading || fetching" role="status">
        {{ loading ? "正在读取会话…" : "正在核验片段…" }}
      </div>
      <template v-else-if="preview">
        <strong
          >{{ formatEngineLabel(preview.engine) }} ·
          {{ preview.role === "user" ? "用户" : "助手" }} →
          {{
            handoff
              ? engine
                ? formatEngineLabel(engine)
                : "请选择接收方"
              : destination
                ? formatEngineLabel(destination)
                : "待核对"
          }}
          · {{ preview.reference.length }} 字符</strong
        >
        <pre class="dw-source-preview" aria-label="即将引用的片段">{{ preview.content }}</pre>
      </template>
      <label v-if="handoff && sameSession" class="dw-field">
        <span class="dw-field-label">新段首条指令</span>
        <textarea
          aria-label="新段首条指令"
          v-model="instruction"
          :disabled="pending"
          rows="3"
          maxlength="64000"
          placeholder="输入交给接收模型的指令"
        />
      </label>
    </div>
  </FormModal>
</template>
