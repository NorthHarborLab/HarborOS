<script setup lang="ts">
import { nextTick, onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import { createTranslator } from "@mistyberry/desktop-sdk/ui/locale";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { ChevronDown } from "lucide-vue-next";
import type { Entry } from "./DataGrid.vue";
import { layers } from "../policy";

export interface PolicyEntry extends Entry {
  priority?: number;
}
const t = createTranslator({
  name: { "zh-CN": "分流策略", "en-US": "Policy" },
  match: { "zh-CN": "匹配条件", "en-US": "Match" },
  exit: { "zh-CN": "出口", "en-US": "Outbound" },
  action: { "zh-CN": "操作", "en-US": "Actions" },
  more: { "zh-CN": "更多", "en-US": "More" },
});
const props = defineProps<{ items: PolicyEntry[]; filter: string }>();
const emit = defineEmits<{ action: [name: string, item: Entry] }>();
const [Grid, api] = useVbenVxeGrid<PolicyEntry>({
  persistenceKey: "host-ladder-policies",
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    height: "100%",
    cellConfig: { height: 55 },
    showOverflow: "ellipsis",
    rowConfig: { keyField: "id" },
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    columns: [
      { field: "name", title: t("name"), minWidth: 174, slots: { default: "name" } },
      { field: "detail", title: t("match"), minWidth: 220, slots: { default: "match" } },
      { field: "status", title: t("exit"), minWidth: 128, slots: { default: "exit" } },
      {
        field: "actions",
        title: t("action"),
        width: 166,
        fixed: "right",
        slots: { default: "actions" },
      },
    ],
    proxyConfig: {
      response: { list: "result" },
      ajax: { query: async () => ({ result: props.items, page: { total: props.items.length } }) },
    },
  },
});
const selected = shallowRef<Entry>();
const menu = ref<HTMLDivElement>();
const position = ref({ left: "0px", top: "0px" });
let trigger: HTMLElement | undefined;
function close(restore = false) {
  selected.value = undefined;
  if (restore) trigger?.focus({ preventScroll: true });
  trigger = undefined;
}
function dismiss(e: Event) {
  if (e.target instanceof Node && !menu.value?.contains(e.target) && !trigger?.contains(e.target))
    close();
}
function move(delta: number) {
  const buttons = Array.from(menu.value?.querySelectorAll("button") ?? []);
  const index = buttons.findIndex((b) => b === document.activeElement);
  buttons[(index + delta + buttons.length) % buttons.length]?.focus({ preventScroll: true });
}
async function open(row: Entry, event: MouseEvent) {
  if (trigger === event.currentTarget) return close(true);
  trigger = event.currentTarget as HTMLElement;
  selected.value = row;
  await nextTick();
  if (!trigger || !menu.value) return;
  const box = trigger.getBoundingClientRect(),
    size = menu.value.getBoundingClientRect();
  position.value = {
    left: Math.max(6, Math.min(innerWidth - 6, box.right) - size.width) + "px",
    top:
      Math.max(
        6,
        box.bottom + size.height + 10 > innerHeight ? box.top - size.height - 4 : box.bottom + 4,
      ) + "px",
  };
  move(1);
}
function run(name: string) {
  const row = selected.value;
  close(true);
  if (row) emit("action", name, row);
}
function resize() {
  close();
}
onMounted(() => {
  void api.query();
  document.addEventListener("pointerdown", dismiss, true);
  document.addEventListener("focusin", dismiss, true);
  document.addEventListener("scroll", dismiss, true);
  window.addEventListener("resize", resize);
});
onBeforeUnmount(() => {
  document.removeEventListener("pointerdown", dismiss, true);
  document.removeEventListener("focusin", dismiss, true);
  document.removeEventListener("scroll", dismiss, true);
  window.removeEventListener("resize", resize);
});
watch(
  () => props.items,
  (items) => {
    if (
      selected.value &&
      !items.some(
        (row) =>
          row.id === selected.value?.id &&
          row.name === selected.value.name &&
          row.index === selected.value.index &&
          row.actions.join() === selected.value.actions.join(),
      )
    )
      close();
    if (api.isMounted) void api.query({}, { silent: true });
  },
  { flush: "post" },
);
watch(
  () => props.filter,
  () => {
    close();
    if (api.isMounted) void api.reload();
  },
);
</script>
<template>
  <div class="grid-wrap">
    <Grid>
      <template #name="{ row }">
        <div class="identity" :title="row.name">
          <span class="priority" :class="{ custom: row.index >= 0 }">{{ row.priority }}</span>
          <div>
            <strong>{{ row.name }}</strong
            ><small>{{ layers[row.priority ?? 0] }}</small>
          </div>
        </div>
      </template>
      <template #match="{ row }">
        <div class="condition-text" :title="row.detail">
          {{ row.detail.split(" · ")[0] }}
          <small v-if="row.detail.includes(' · ')">{{
            row.detail.split(" · ").slice(1).join(" · ")
          }}</small>
        </div>
      </template>
      <template #exit="{ row }">
        <span
          class="target"
          :class="{
            direct: row.status === '直连',
            reject: row.status === '拒绝连接',
            off: row.status === '已禁用',
          }"
          :title="row.status"
          >{{ row.status }}</span
        >
      </template>
      <template #actions="{ row }">
        <div class="table-row-actions">
          <button
            v-for="op in row.actions.slice(0, 2)"
            :key="op"
            class="table-row-action"
            @click="emit('action', op, row)"
          >
            {{ op }}
          </button>
          <button
            v-if="row.actions.length > 2"
            class="table-row-action more"
            aria-haspopup="menu"
            :aria-expanded="selected?.id === row.id"
            @click="open(row, $event)"
          >
            {{ t("more") }}<ChevronDown :size="14" />
          </button>
        </div>
      </template>
    </Grid>
    <Teleport to="body">
      <div
        v-if="selected"
        ref="menu"
        role="menu"
        class="policy-menu"
        :style="position"
        :aria-label="selected.name"
        @keydown.down.prevent="move(1)"
        @keydown.up.prevent="move(-1)"
        @keydown.esc.stop.prevent="close(true)"
      >
        <button
          v-for="name in selected.actions.slice(2)"
          :key="name"
          type="button"
          role="menuitem"
          :class="{ danger: name === '移除' }"
          @click="run(name)"
        >
          {{ name }}
        </button>
      </div>
    </Teleport>
  </div>
</template>
<style scoped>
.identity {
  display: flex;
  gap: 10px;
  align-items: center;
}
.identity div,
.identity strong,
.identity small,
.condition-text,
.condition-text small,
.target {
  display: block;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  line-height: 19px;
}
.priority {
  display: grid;
  place-items: center;
  flex: none;
  font-variant-numeric: tabular-nums;
  width: 26px;
  height: 26px;
  border-radius: 6px;
  background: var(--surface-subtle);
  color: var(--text-muted);
}
.priority.custom {
  background: var(--accent-soft);
  color: var(--accent-text);
}
.identity strong {
  font-size: 13px;
  font-weight: 600;
}
.identity small,
.condition-text small {
  font-size: 12px;
  color: var(--text-muted);
}
.target {
  font-weight: 500;
  color: var(--accent-text);
}
.target.direct {
  color: var(--success);
}
.target.reject,
.danger {
  color: var(--danger);
}
.target.off {
  color: var(--text-muted);
}
.target::before {
  content: "";
  display: inline-block;
  width: 6px;
  height: 6px;
  margin-inline-end: 7px;
  vertical-align: 2px;
  background: currentColor;
  border-radius: 50%;
}
.more {
  display: inline-flex;
  gap: 2px;
  align-items: center;
}
.policy-menu {
  position: fixed;
  z-index: 110;
  display: grid;
  min-width: 128px;
  max-height: calc(100vh - 12px);
  overflow: auto;
  background: var(--surface-elevated);
  color: var(--text);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-soft);
  border-radius: 8px;
  padding: 4px;
}
.policy-menu button {
  text-align: start;
  border: 0;
  border-radius: 6px;
  padding: 7px 12px;
  font: inherit;
  font-size: 13px;
  background: transparent;
}
.policy-menu button:not(.danger) {
  color: var(--text);
}
.policy-menu button:hover,
.policy-menu button:focus-visible {
  background: var(--control-hover);
}
</style>
