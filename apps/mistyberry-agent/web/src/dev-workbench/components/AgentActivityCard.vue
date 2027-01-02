<script setup lang="ts">
import { computed } from "vue";
import {
  ChevronRight,
  ChevronDown,
  ListChecks,
  Wrench,
  ChartNoAxesColumn,
  FileDiff,
} from "lucide-vue-next";
import type { CoalescedSessionBlock } from "../definitions/types";
import { activity } from "../helpers/activity";
import InlinePatch from "./InlinePatch.vue";
const props = defineProps<{ block: CoalescedSessionBlock; expanded: boolean }>();
const emit = defineEmits<{ toggle: [] }>();
const card = computed(() => activity(props.block));
const icon = computed(() =>
  card.value.plan
    ? ListChecks
    : card.value.usage
      ? ChartNoAxesColumn
      : card.value.changes.length
        ? FileDiff
        : Wrench,
);
</script>
<template>
  <article
    class="dw-tool-card"
    :class="{ 'dw-activity-failed': card.failed }"
    data-testid="event-block-tool"
  >
    <button type="button" class="dw-tool-head" :aria-expanded="expanded" @click="emit('toggle')">
      <component :is="expanded ? ChevronDown : ChevronRight" :size="14" />
      <component :is="icon" :size="14" />
      <strong class="dw-truncate">{{ card.title }}</strong>
      <span class="dw-spacer" />
      <span v-if="card.status" class="dw-activity-state">{{ card.status }}</span>
    </button>
    <div v-if="expanded" class="dw-activity-body">
      <div
        v-if="card.server || card.duration || card.exit || card.truncated"
        class="dw-activity-meta"
      >
        <span v-if="card.server">{{ card.server }}</span>
        <span v-if="card.duration">{{ card.duration }}</span
        ><span v-if="card.exit">{{ card.exit }}</span>
        <strong v-if="card.truncated">仅展示部分内容</strong>
      </div>
      <pre
        v-if="card.title.length > 30 || block.payload?.type === 'commandExecution'"
        class="dw-activity-title dw-mono"
        >{{ card.title }}</pre>
      <pre v-if="card.output" class="dw-tool-output dw-mono">{{ card.output }}</pre>
      <ol v-if="card.plan" class="dw-plan-list">
        <li
          v-for="(step, index) in card.steps"
          :key="index"
          :class="{
            'dw-plan-done': step.status === '已完成',
            'dw-plan-active': step.status === '执行中',
          }"
        >
          <span>{{ step.status || "未报告" }}</span>
          <div>{{ step.text }}</div>
        </li>
        <li v-if="!card.steps.length">暂无计划步骤</li>
      </ol>
      <dl v-if="card.usage" class="dw-usage">
        <div v-for="item in card.stats.items" :key="item.label">
          <dt>{{ item.label }}</dt>
          <dd>{{ item.value }}</dd>
        </div>
        <div v-if="!card.stats.items.length">未报告用量</div>
      </dl>
      <InlinePatch
        v-for="(change, i) in card.changes"
        :key="i"
        :kind="change.kind"
        :path="change.path"
        :source="change.diff"
        :truncated="change.truncated"
      />
    </div>
  </article>
</template>
