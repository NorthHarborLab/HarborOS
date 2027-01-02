<script setup lang="ts">
import type { DesktopMatchedIntentHandler } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { ChevronDown, Shield } from "lucide-vue-next";
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import type { HostPortsModuleApi } from "../api";
import { hostPortsColumns } from "../definitions/columns";
import type {
  DesktopHostPortItem,
  DesktopHostPortProtocol,
  DesktopHostPortsList,
  PortFilterState,
} from "../definitions/types";
import {
  buildHostPortsQuery,
  isValidTcpPort,
  classifyPortExposure,
  classifyProtocolMeta,
  describePreviewDisabledReason,
  describeTerminateDisabledReason,
  errorMessage,
  sortHostPortItems,
} from "../helpers";

const props = defineProps<{
  api: HostPortsModuleApi;
  filter: PortFilterState;
  canPreview: boolean;
  canManage: boolean;
  activePreviewPort: number | null;
  focusedPort: number | null;
  previewBusy: boolean;
  terminateBusy: boolean;
  modalBlocking: boolean;
  debugHttpHandlers?: DesktopMatchedIntentHandler[];
  canRevealDir?: boolean;
  canProxyPort?: boolean;
  canPrefillFirewall?: boolean;
}>();

const emit = defineEmits<{
  notify: [message: string, kind?: "success" | "error"];
  "list-loaded": [payload: DesktopHostPortsList];
  "filter-pid": [pid: number];
  "preview-port": [port: number];
  "open-new-tab": [port: number];
  "reveal-dir": [workingDirectory: string];
  "prefill-firewall": [port: number, protocol: DesktopHostPortProtocol];
  "proxy-port": [port: number];
  "debug-http": [handler: DesktopMatchedIntentHandler, port: number];
  "request-terminate": [item: DesktopHostPortItem];
}>();

const moreMenu = ref<HTMLElement>();
const selectedRow = ref<DesktopHostPortItem>();
let menuTrigger: HTMLElement | undefined;

function isMenuOpen(menu: HTMLElement | undefined): boolean {
  if (!menu) return false;
  try {
    return menu.matches(":popover-open");
  } catch {
    return false;
  }
}

function closeMoreMenu(): void {
  if (isMenuOpen(moreMenu.value)) {
    moreMenu.value?.hidePopover();
  }
}

async function showMore(event: MouseEvent, row: DesktopHostPortItem): Promise<void> {
  const button = event.currentTarget;
  const menu = moreMenu.value;
  if (!(button instanceof HTMLElement) || !menu) return;
  if (isMenuOpen(menu)) {
    menu.hidePopover();
    if (button === menuTrigger) return;
  }
  menuTrigger = button;
  selectedRow.value = row;
  await nextTick();
  const rect = button.getBoundingClientRect();
  menu.showPopover();
  const maxLeft = Math.max(4, window.innerWidth - menu.offsetWidth - 4);
  menu.style.left = `${Math.max(4, Math.min(rect.right - menu.offsetWidth, maxLeft))}px`;
  menu.style.top = `${
    rect.bottom + menu.offsetHeight + 6 < window.innerHeight
      ? rect.bottom + 4
      : Math.max(4, rect.top - menu.offsetHeight - 4)
  }px`;
  const focusTarget =
    menu.querySelector<HTMLButtonElement>("button:not(:disabled)") ??
    menu.querySelector<HTMLButtonElement>("button");
  focusTarget?.focus({ preventScroll: true });
}

function handleMenuToggle(): void {
  if (!isMenuOpen(moreMenu.value)) {
    selectedRow.value = undefined;
  }
}

function handleMenuEscape(): void {
  closeMoreMenu();
  menuTrigger?.focus({ preventScroll: true });
}

function runMenuAction(action: (row: DesktopHostPortItem) => void): void {
  const row = selectedRow.value;
  if (!row) return;
  closeMoreMenu();
  action(row);
}

const [PortsGrid, gridApi] = useVbenVxeGrid<DesktopHostPortItem>({
  persistenceKey: "host-ports-grid-v2",
  permissionResource: "host.ports",
  dataRefreshBlocked: () =>
    props.terminateBusy || props.modalBlocking || Boolean(selectedRow.value),
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: hostPortsColumns(),
    height: "100%",
    rowConfig: { keyField: "key", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    sortConfig: {
      remote: true,
      trigger: "cell",
      defaultSort: { field: "port", order: "asc" },
      orders: ["asc", "desc", null],
    },
    proxyConfig: {
      sort: true,
      response: { list: "result" },
      ajax: {
        query: async ({ sort, sorts }) => {
          try {
            const query = buildHostPortsQuery(props.filter);
            const response = await props.api.listPorts(query);
            emit("list-loaded", response);
            const sorted = sortHostPortItems(response.items, { sort, sorts });
            if (selectedRow.value) {
              const latest = sorted.find((item) => item.key === selectedRow.value?.key);
              if (latest) {
                selectedRow.value = latest;
              } else {
                closeMoreMenu();
              }
            }
            return {
              result: sorted,
              page: { total: sorted.length },
            };
          } catch (error) {
            emit("notify", errorMessage(error, "加载宿主机监听端口列表失败"), "error");
            return {
              result: [],
              page: { total: 0 },
            };
          }
        },
      },
    },
  },
});

watch(
  () =>
    [props.filter.search, props.filter.protocol, props.filter.exposure, props.filter.pid] as const,
  async () => {
    if (gridApi.isMounted) {
      await gridApi.reload();
    }
  },
  { flush: "post" },
);

async function refresh(silent = false): Promise<void> {
  if (!gridApi.isMounted) return;
  if (silent && (props.terminateBusy || props.modalBlocking)) return;
  await gridApi.query({}, { silent });
}

async function reload(): Promise<void> {
  if (!gridApi.isMounted) return;
  await gridApi.reload();
}

defineExpose({ refresh, reload });

onMounted(async () => {
  await nextTick();
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
});

onBeforeUnmount(() => {
  closeMoreMenu();
});
</script>

<template>
  <section
    class="hp-grid-workspace"
    aria-label="宿主机监听端口主表"
    data-testid="ports-grid-workspace"
    @scroll.capture="closeMoreMenu()"
  >
    <PortsGrid>
      <template #port="{ row }">
        <div
          class="hp-port-cell"
          :class="{
            'is-focused': focusedPort === row.port,
            'is-previewing': activePreviewPort === row.port && row.protocol === 'tcp',
          }"
        >
          <strong class="hp-port-number hp-mono hp-num">:{{ row.port }}</strong>
          <span v-if="row.isMistyBerryPort" class="hp-core-tag" data-tone="info">
            <Shield :size="12" />
            <span>核心保护</span>
          </span>
          <span v-else-if="row.isProtected" class="hp-core-tag" data-tone="warning">
            <Shield :size="12" />
            <span>系统保护</span>
          </span>
          <span
            v-if="activePreviewPort === row.port && row.protocol === 'tcp'"
            class="hp-core-tag"
            data-tone="accent"
          >
            预览中
          </span>
        </div>
      </template>

      <template #protocol="{ row }">
        <div class="hp-proto-cell">
          <span class="hp-pill" :data-tone="classifyProtocolMeta(row.protocol).tone">
            {{ classifyProtocolMeta(row.protocol).label }}
          </span>
          <span v-if="row.ipFamily === 'ipv6'" class="hp-ipfamily-tag hp-mono">v6</span>
          <small class="hp-proto-state hp-mono">{{ row.state }}</small>
        </div>
      </template>

      <template #address="{ row }">
        <div class="hp-address-cell">
          <code class="hp-address-text hp-mono">
            {{ row.localAddress }}
          </code>
          <span class="hp-pill" :data-tone="classifyPortExposure(row.exposure).tone">
            {{ classifyPortExposure(row.exposure).label }}
          </span>
        </div>
      </template>

      <template #process="{ row }">
        <div v-if="row.processName || row.pid !== null" class="hp-process-cell">
          <strong class="hp-process-name">
            {{ row.processName || "未知名称" }}
          </strong>
          <button
            v-if="row.pid !== null"
            type="button"
            class="hp-pid-badge hp-mono hp-num"
            :aria-description="`点击仅筛选 PID ${row.pid} 监听的全部端口`"
            @click="emit('filter-pid', row.pid)"
          >
            PID {{ row.pid }}
          </button>
        </div>
        <span v-else class="hp-unknown-proc"> 未知（需 mistyberry-host-agent） </span>
      </template>

      <template #username="{ row }">
        <span v-if="row.username" class="hp-mono hp-num">
          {{ row.username }}
        </span>
        <span v-else class="hp-muted">—</span>
      </template>

      <template #command="{ row }">
        <div v-if="row.commandLine || row.workingDirectory" class="hp-cmd-cell">
          <span v-if="row.commandLine" class="hp-cmd-line hp-mono">
            {{ row.commandLine }}
          </span>
          <small v-if="row.workingDirectory" class="hp-cwd-line hp-mono">
            目录: {{ row.workingDirectory }}
          </small>
        </div>
        <span v-else class="hp-muted">—</span>
      </template>

      <template #actions="{ row }">
        <div class="table-row-actions">
          <button
            v-if="canRevealDir"
            type="button"
            class="table-row-action"
            :disabled="!row.workingDirectory"
            :aria-description="
              row.workingDirectory
                ? `在本地文件中定位工作目录 ${row.workingDirectory}`
                : '该端口未识别到进程工作目录'
            "
            @click="row.workingDirectory && emit('reveal-dir', row.workingDirectory)"
          >
            打开目录
          </button>
          <button
            v-if="canRevealDir"
            type="button"
            class="table-row-action"
            data-danger="true"
            :disabled="!row.canTerminate || terminateBusy"
            :aria-description="describeTerminateDisabledReason(row, canManage)"
            @click="emit('request-terminate', row)"
          >
            结束进程
          </button>
          <button
            type="button"
            class="table-row-action hp-more-trigger"
            popovertarget="port-more-options"
            aria-controls="port-more-options"
            :aria-expanded="selectedRow?.key === row.key"
            :data-testid="`port-more-${row.port}`"
            @click.prevent.stop="showMore($event, row)"
          >
            更多<ChevronDown :size="14" />
          </button>
        </div>
      </template>
    </PortsGrid>

    <div
      id="port-more-options"
      ref="moreMenu"
      popover="auto"
      role="group"
      aria-label="更多端口操作"
      class="hp-port-menu"
      @toggle="handleMenuToggle"
      @keydown.esc.prevent="handleMenuEscape"
    >
      <template v-if="selectedRow">
        <button
          type="button"
          :disabled="!selectedRow.canPreviewPort || previewBusy"
          :aria-description="describePreviewDisabledReason(selectedRow, canPreview)"
          @click="runMenuAction((row) => emit('preview-port', row.port))"
        >
          Web 预览
        </button>
        <button
          type="button"
          :disabled="!selectedRow.canPreviewPort || previewBusy"
          :aria-description="describePreviewDisabledReason(selectedRow, canPreview)"
          @click="runMenuAction((row) => emit('open-new-tab', row.port))"
        >
          新标签打开
        </button>
        <template v-if="isValidTcpPort(selectedRow)">
          <button
            v-for="handler in debugHttpHandlers ?? []"
            :key="`${handler.appId}:${handler.intentId}`"
            type="button"
            :aria-description="`发送到「${handler.intentName}」(http://127.0.0.1:${selectedRow.port})`"
            :data-testid="`port-debug-http-${handler.appId}-${selectedRow.port}`"
            @click="runMenuAction((row) => emit('debug-http', handler, row.port))"
          >
            {{ handler.intentName }}
          </button>
        </template>
        <button
          v-if="canProxyPort && isValidTcpPort(selectedRow)"
          type="button"
          :aria-description="`在反向代理网关中预填上游端口 ${selectedRow.port}`"
          @click="runMenuAction((row) => emit('proxy-port', row.port))"
        >
          反向代理
        </button>
        <button
          v-if="canPrefillFirewall"
          type="button"
          :aria-description="`在宿主机防火墙中预填端口 ${selectedRow.port}/${selectedRow.protocol.toUpperCase()} 规则`"
          @click="runMenuAction((row) => emit('prefill-firewall', row.port, row.protocol))"
        >
          防火墙规则
        </button>
      </template>
    </div>
  </section>
</template>
