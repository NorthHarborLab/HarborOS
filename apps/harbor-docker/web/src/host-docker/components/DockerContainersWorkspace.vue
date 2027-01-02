<script setup lang="ts">
import { t } from "../i18n";
import type {
  DesktopHostDockerContainerAction,
  DesktopHostDockerContainerItem,
  DesktopHostDockerOverview,
  DesktopHostDockerStackSummary,
  DesktopHostDockerContainerSortField,
  DesktopHostDockerSortOrder,
} from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { ChevronDown, ChevronRight, Info, Layers, Search, Shield } from "lucide-vue-next";
import { computed, nextTick, onMounted, ref, watch } from "vue";
import { containerTree, type ContainerRow } from "../stackProjects";
import { containerColumns, containerFields } from "../definitions/columns";
import {
  availableContainerLifecycleActions,
  classifyContainerStateTone,
  formatBytes,
  formatContainerStateLabel,
  formatCpuPercent,
  formatDateTime,
  formatPortBindings,
  getContainerActionMeta,
  isContainerRunning,
  mapColumnToContainerSortField,
  sortDockerContainers,
} from "../helpers";
import { useSelection } from "../selection";
import GridColumns from "./GridColumns.vue";
const props = defineProps<{
  items: DesktopHostDockerContainerItem[];
  projects?: DesktopHostDockerStackSummary[];
  overview?: DesktopHostDockerOverview;
  usage?: { cpu: number | null; memory: number | null };
  project?: boolean;
  canManage: boolean;
  busy: boolean;
}>();
const emit = defineEmits<{
  notify: [message: string, kind?: "success" | "error"];
  "request-action": [row: DesktopHostDockerContainerItem, action: DesktopHostDockerContainerAction];
  "open-logs": [row: DesktopHostDockerContainerItem];
  "open-exec": [row: DesktopHostDockerContainerItem];
  "open-project": [name: string];
  "import-stack": [stack: DesktopHostDockerStackSummary];
}>();
const current = defineModel<string>("current");
const { selected, checked, partial, toggle, copyIds } = useSelection((message, kind) =>
  emit("notify", message, kind),
);
const onlyRunning = ref(false);
const search = ref("");
const charts = ref(false);
const expansion = ref(new Map<string, boolean>());
const fields = ref(props.project ? ["state", "image", "ports"] : ["shortId", "image", "ports"]);
const sortBy = ref<DesktopHostDockerContainerSortField>("name");
const order = ref<DesktopHostDockerSortOrder>("asc");
const tree = computed(() => {
  const items = sortDockerContainers(props.items, sortBy.value, order.value);
  if (props.project)
    return {
      ids: items.map((item) => item.id),
      count: 0,
      result: items.map((member) => ({
        member,
        id: member.id,
        name: member.name,
        ids: [member.id],
      })),
    };
  return containerTree(
    items,
    props.projects ?? [],
    search.value,
    onlyRunning.value,
    expansion.value,
    sortBy.value === "name" && order.value === "desc",
  );
});
const [ContainerGrid, gridApi] = useVbenVxeGrid<ContainerRow>({
  persistenceKey: props.project ? "host-docker-members" : "host-docker-tree",
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridEvents: {
    cellClick: ({ row }) => {
      if (props.project && row.member) current.value = row.id;
    },
  },
  gridOptions: {
    columns: containerColumns(fields.value, !!props.project, props.canManage),
    height: "100%",
    cellConfig: { height: props.project ? 34 : 30, padding: false },
    rowConfig: { keyField: "id", isHover: true, isCurrent: !props.project },
    rowClassName: ({ row }) => (row.id === current.value ? "hd-active-row" : ""),
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    sortConfig: { remote: true, trigger: "cell", defaultSort: { field: "name", order: "asc" } },
    proxyConfig: {
      sort: true,
      response: { list: "result" },
      ajax: {
        query: async ({ sort }) => {
          if (sort?.field && (sort.order === "asc" || sort.order === "desc")) {
            sortBy.value = mapColumnToContainerSortField(sort.field) ?? "name";
            order.value = sort.order;
          }
          const result = tree.value.result;
          return { result, page: { total: result.length } };
        },
      },
    },
  },
});
async function reload() {
  await nextTick();
  if (gridApi.isMounted) await gridApi.reload();
}
watch([() => props.items, search, onlyRunning], () => {
  selected.value.clear();
});
watch(search, () => expansion.value.clear());
watch([() => props.items, () => props.projects, search, onlyRunning, expansion], reload, {
  deep: true,
});
watch([fields, () => props.canManage], () =>
  gridApi.setGridOptions({
    columns: containerColumns(fields.value, !!props.project, props.canManage),
  }),
);
onMounted(reload);
</script>
<template>
  <section
    class="hd-workspace hd-list"
    :class="{ 'hd-members': project }"
    :aria-label="t('Docker 容器工作区')"
  >
    <template v-if="!project">
      <h2>
        {{ t("容器") }} <span>{{ items.length }}</span>
      </h2>
      <div class="metrics">
        <div>
          <span>{{ t("容器 CPU 使用率") }} <Info :size="14" /></span>
          <strong>{{ formatCpuPercent(usage?.cpu) }}</strong> /
          {{ overview?.cpus ? overview.cpus * 100 + "% (" + overview.cpus + t(" 核)") : "—" }}
          <progress
            v-if="charts && overview?.cpus && usage?.cpu != null"
            :value="usage.cpu"
            :max="overview.cpus * 100"
            :aria-label="t('容器 CPU 使用率')"
          />
        </div>
        <div>
          <span>{{ t("容器内存使用量") }} <Info :size="14" /></span>
          <strong>{{ formatBytes(usage?.memory) }}</strong> /
          {{ formatBytes(overview?.memoryTotalBytes) }}
          <progress
            v-if="charts && overview?.memoryTotalBytes && usage?.memory != null"
            :value="usage.memory"
            :max="overview.memoryTotalBytes"
            :aria-label="t('容器内存占比')"
          />
        </div>
        <button
          class="hd-link"
          :disabled="
            !charts &&
            (!overview?.cpus || usage?.cpu == null) &&
            (!overview?.memoryTotalBytes || usage?.memory == null)
          "
          :aria-pressed="charts"
          @click="charts = !charts"
        >
          {{ charts ? t("隐藏") : t("显示") }}{{ t("图表") }}
        </button>
      </div>
      <div class="hd-tools">
        <label class="hd-search-form"
          ><Search :size="16" /><input
            v-model="search"
            type="search"
            :placeholder="t('搜索容器或项目')"
            :aria-label="t('搜索容器或项目')"
            data-testid="docker-containers-search"
        /></label>
        <GridColumns v-model="fields" compact :options="containerFields" />
        <label class="hd-check"
          ><input v-model="onlyRunning" type="checkbox" />{{ t("仅显示运行中的容器") }}</label
        >
      </div>
    </template>
    <div v-if="selected.size" class="hd-tools">
      <button class="hd-link" @click="copyIds">{{ t("复制所选 ID (") }}{{ selected.size }})</button
      ><button class="hd-link" @click="selected.clear()">{{ t("取消选择") }}</button>
    </div>
    <div class="hd-grid-box">
      <ContainerGrid>
        <template #selectAll
          ><input
            type="checkbox"
            :aria-label="t('全选筛选结果')"
            :checked="checked(tree.ids)"
            :indeterminate="partial(tree.ids)"
            @change="toggle(tree.ids)"
        /></template>
        <template #selection="{ row }"
          ><input
            type="checkbox"
            :aria-label="t('选择 ') + row.name"
            :checked="checked(row.ids)"
            :indeterminate="partial(row.ids)"
            @click.stop
            @change="toggle(row.ids)"
        /></template>
        <template #container="{ row }">
          <div v-if="!row.member" class="hd-inline">
            <button
              class="hd-link"
              :aria-expanded="row.expanded"
              :aria-label="(row.expanded ? t('折叠 ') : t('展开 ')) + row.name"
              @click="expansion.set(row.name, !row.expanded)"
            >
              <ChevronDown v-if="row.expanded" :size="16" /><ChevronRight v-else :size="16" />
            </button>
            <Layers :size="16" />
            <button
              class="hd-name hd-group"
              :disabled="!row.project"
              :aria-description="row.name"
              @click="emit('open-project', row.name)"
            >
              {{ row.name }}
            </button>
            <span class="hd-muted">{{ row.running }}/{{ row.total }}</span>
          </div>
          <div v-else class="hd-inline" :class="{ child: !project && row.member.composeProject }">
            <i
              v-if="!project"
              class="hd-dot"
              :data-tone="classifyContainerStateTone(row.member.state)"
            />
            <button
              class="hd-name"
              :aria-description="row.name + ' · ' + row.member.status"
              @click="project ? (current = row.id) : emit('open-logs', row.member)"
            >
              {{ row.name }}
            </button>
            <Shield v-if="row.member.protected" :size="14" :aria-label="t('平台核心容器')" />
          </div>
        </template>
        <template #shortId="{ row }"
          ><span class="hd-mono">{{ row.member?.shortId ?? "—" }}</span></template
        >
        <template #state="{ row }"
          ><span v-if="row.member" class="hd-inline"
            ><i class="hd-dot" :data-tone="classifyContainerStateTone(row.member.state)" />{{
              formatContainerStateLabel(row.member.state)
            }}</span
          ><span v-else>—</span></template
        >
        <template #image="{ row }">{{ row.member?.image ?? "—" }}</template>
        <template #ports="{ row }"
          ><span v-if="row.member?.ports.length" class="hd-port"
            >{{ formatPortBindings(row.member.ports, 1).visible[0]?.replace("→", ":")
            }}<template v-if="formatPortBindings(row.member.ports, 1).overflowCount">
              +{{ formatPortBindings(row.member.ports, 1).overflowCount }}</template
            ></span
          ><span v-else>—</span></template
        >
        <template #cpu="{ row }">{{ formatCpuPercent(row.member?.cpuPercent) }}</template>
        <template #memory="{ row }"
          ><span v-if="row.member">{{ formatBytes(row.member.memoryUsageBytes) }}</span></template
        >
        <template #networkCreated="{ row }"
          ><span v-if="row.member"
            >↓{{ formatBytes(row.member.networkRxBytes) }} ↑{{
              formatBytes(row.member.networkTxBytes)
            }}
            · {{ formatDateTime(row.member.createdAt) }}</span
          ></template
        >
        <template #actions="{ row }">
          <div class="table-row-actions">
            <template v-if="row.member">
              <template v-if="canManage">
                <button
                  v-for="act in availableContainerLifecycleActions(row.member)"
                  :key="act"
                  class="table-row-action"
                  :disabled="busy"
                  @click.stop="emit('request-action', row.member, act)"
                >
                  {{ getContainerActionMeta(act).label }}
                </button>
              </template>
              <button class="table-row-action" @click.stop="emit('open-logs', row.member)">
                {{ t("日志") }}
              </button>
              <template v-if="canManage && !project">
                <button
                  v-if="isContainerRunning(row.member)"
                  class="table-row-action"
                  :disabled="busy"
                  @click="emit('open-exec', row.member)"
                >
                  {{ t("终端") }}
                </button>
                <button
                  class="table-row-action"
                  data-danger="true"
                  :disabled="busy"
                  @click="emit('request-action', row.member, 'remove')"
                >
                  {{ t("删除") }}
                </button>
              </template>
            </template>
            <template v-else-if="row.project">
              <button class="table-row-action" @click="emit('open-project', row.name)">
                {{ t("详情") }}
              </button>
              <button
                v-if="canManage && !row.project.managed"
                class="table-row-action"
                :disabled="busy"
                @click="emit('import-stack', row.project)"
              >
                {{ t("导入纳管") }}
              </button>
            </template>
          </div>
        </template>
      </ContainerGrid>
    </div>
    <div v-if="!project" class="hd-count">
      {{ tree.count }} {{ t("个项目 ·") }} {{ tree.ids.length }} {{ t("个容器") }}
    </div>
  </section>
</template>
<style scoped>
.metrics {
  display: grid;
  grid-template-columns: 1fr 1fr auto;
  align-items: start;
  margin: 12px 0 8px 12px;
  color: var(--text-muted);
  line-height: 24px;
}
.metrics span {
  display: flex;
  align-items: center;
  gap: 8px;
  color: var(--text);
}
.metrics strong {
  font-size: 18px;
  font-weight: 600;
  color: var(--hd-live);
  margin-right: 6px;
}
.metrics progress {
  display: block;
  width: 80%;
  height: 6px;
  accent-color: var(--hd-live);
}
.child {
  padding-left: 32px;
}
.hd-port {
  color: var(--accent);
}
</style>
