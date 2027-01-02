<script setup lang="ts">
import {
  AppSidebarLayout,
  createFallbackUuid,
  createTranslator,
  formatDesktopDateTime,
  useWindowSettings,
  type AppNavItem,
  type LadderEvaluation,
  type LadderPolicy,
  type LadderProbe,
  type LadderState,
} from "@mistyberry/desktop-sdk";
import { computed, defineAsyncComponent, ref, watch } from "vue";
import { CalendarClock, Pause, Play, Plus, RefreshCw, Search } from "lucide-vue-next";
import SubscriptionReport from "./components/SubscriptionReport.vue";
import RefreshScheduleModal from "./components/RefreshScheduleModal.vue";
import LadderLogView from "./components/LadderLogView.vue";
import LadderDnsView from "./components/LadderDnsView.vue";
import LadderPolicyTable, { type PolicyEntry } from "./components/LadderPolicyTable.vue";
import LadderProbeView from "./components/LadderProbeView.vue";
import { layer, layers, probe, references, ruleProbe } from "./policy";
import { navigation, modes } from "./definitions/constants";
import type { Application, Client, Editor, Page, TrafficUsage } from "./definitions/types";
import { engineName, networkText, type Engine, type EnginePolicy } from "./network";
import { callJson, useLadder } from "./api";
import { useLadderBatch } from "./batch";
import LadderBatchBar from "./components/LadderBatchBar.vue";
import { nodeText } from "./nodes";
import LadderInterfaces from "./components/LadderInterfaces.vue";
import { interfaceAdvice, type VirtualInterface } from "./interfaces";
import LadderGeo from "./components/LadderGeo.vue";
import LadderHealth from "./components/LadderHealth.vue";
import { nodeStatus } from "./health";
import { useNodeLocations, type NodeLocations } from "./locations";
import { failureMode, fallbackText } from "./fallback";
import { bytes, nodeTraffic } from "./telemetry";
import { defaultMinutes, validMinutes } from "./rateWindow";
import FlowView from "./components/FlowView.vue";
import Applications from "./components/LadderApplications.vue";
import LadderEditor from "./components/LadderEditor.vue";
import LadderTunSwitch from "./components/LadderTunSwitch.vue";
import DataGrid, { type Entry } from "./components/DataGrid.vue";

const TrafficOverview = defineAsyncComponent(() => import("./components/TrafficOverview.vue"));

const props = defineProps<{ client: Client }>();
const {
  api,
  feedback,
  loading,
  state,
  page,
  access,
  busy,
  remaining,
  label,
  apps,
  choices,
  points,
  rateNow,
  routes,
  execute,
  control,
  accept,
  elevated,
  reload,
  logs,
  connections,
  tick,
  retrying,
} = useLadder(props.client);

const uiText = createTranslator({
  navOverview: { "zh-CN": "概览", "en-US": "Overview" },
  navInterfaces: { "zh-CN": "虚拟网卡", "en-US": "Virtual Interfaces" },
  navApps: { "zh-CN": "应用分流", "en-US": "App Routing" },
  navPolicies: { "zh-CN": "分流策略", "en-US": "Routing Rules" },
  navSets: { "zh-CN": "规则集", "en-US": "Rule Sets" },
  navDns: { "zh-CN": "DNS 管理", "en-US": "DNS" },
  navNodes: { "zh-CN": "代理节点", "en-US": "Proxies" },
  navSubscriptions: { "zh-CN": "订阅", "en-US": "Subscriptions" },
  navConnections: { "zh-CN": "实时连接", "en-US": "Connections" },
  navProbe: { "zh-CN": "分流测试", "en-US": "Route Probe" },
  navLogs: { "zh-CN": "日志", "en-US": "Logs" },
  navSettings: { "zh-CN": "设置", "en-US": "Settings" },
  groupTraffic: { "zh-CN": "流量管理", "en-US": "Traffic" },
  groupProxy: { "zh-CN": "代理管理", "en-US": "Proxies" },
  groupDiagnostics: { "zh-CN": "监控诊断", "en-US": "Diagnostics" },
  groupSystem: { "zh-CN": "系统设置", "en-US": "System" },
  statusRunning: { "zh-CN": "运行中", "en-US": "Running" },
  statusStopped: { "zh-CN": "已停止", "en-US": "Stopped" },
  statusRetry: { "zh-CN": "正在重试连接…", "en-US": "Reconnecting…" },
  statusNotReady: { "zh-CN": "未就绪", "en-US": "Not ready" },
  defaultExit: { "zh-CN": "默认出口", "en-US": "Default exit" },
  draftVersion: { "zh-CN": "草稿 v{version}", "en-US": "Draft v{version}" },
  runningVersion: { "zh-CN": "运行 v{version}", "en-US": "Active v{version}" },
  notRunning: { "zh-CN": "未运行", "en-US": "Inactive" },
  refresh: { "zh-CN": "刷新", "en-US": "Refresh" },
  publishConfig: { "zh-CN": "发布配置", "en-US": "Publish" },
  startProxy: { "zh-CN": "启动代理", "en-US": "Start proxy" },
  pauseProxy: { "zh-CN": "暂停代理", "en-US": "Pause proxy" },
  pendingRollback: {
    "zh-CN": "网络已变更，{seconds} 秒后自动回滚",
    "en-US": "Network changed. Auto-rollback in {seconds}s",
  },
  confirmKeep: { "zh-CN": "确认保留", "en-US": "Keep changes" },
  rollbackNow: { "zh-CN": "立即回滚", "en-US": "Roll back now" },
  geoLibrary: { "zh-CN": "地理规则库", "en-US": "Geo data" },
  customSets: { "zh-CN": "自定义规则集", "en-US": "Custom sets" },
  geoSaved: {
    "zh-CN": "规则库和分流已保存，发布后生效",
    "en-US": "Saved. Publish to apply the data and rules.",
  },
  viewList: { "zh-CN": "列表", "en-US": "List" },
  viewFlow: { "zh-CN": "流向图", "en-US": "Flow map" },
  tabNodes: { "zh-CN": "节点", "en-US": "Proxies" },
  tabGroups: { "zh-CN": "代理组", "en-US": "Proxy groups" },
  searchAppsPlaceholder: {
    "zh-CN": "搜索应用或可执行路径",
    "en-US": "Search apps or executable paths",
  },
  searchPlaceholder: { "zh-CN": "搜索", "en-US": "Search" },
  filterLabel: { "zh-CN": "筛选", "en-US": "Filter" },
  filterAll: { "zh-CN": "全部状态", "en-US": "All states" },
  filterRunning: { "zh-CN": "运行中", "en-US": "Running" },
  filterStopped: { "zh-CN": "已停止", "en-US": "Stopped" },
  filterConfigured: { "zh-CN": "已配置", "en-US": "Configured" },
  filterUnconfigured: { "zh-CN": "未配置", "en-US": "Unconfigured" },
  testRouting: { "zh-CN": "测试分流", "en-US": "Test route" },
  offlineSimulation: {
    "zh-CN": "离线模拟 · 不建立连接",
    "en-US": "Offline simulation · No live traffic",
  },
  scheduleButton: { "zh-CN": "订阅自动刷新计划", "en-US": "Auto-refresh schedule" },
  backButton: { "zh-CN": "返回", "en-US": "Back" },
  choosePreset: { "zh-CN": "选择预设", "en-US": "Presets" },
  actionAddApp: { "zh-CN": "添加应用", "en-US": "Add app" },
  actionAddGroup: { "zh-CN": "添加代理组", "en-US": "Add group" },
  actionImportNodes: { "zh-CN": "导入节点", "en-US": "Import nodes" },
  actionNewRuleSet: { "zh-CN": "新建规则集", "en-US": "New rule set" },
  actionAddPolicy: { "zh-CN": "添加策略", "en-US": "Add rule" },
  actionAddSubscription: { "zh-CN": "添加订阅", "en-US": "Add subscription" },
  actionNetworkSettings: { "zh-CN": "网络设置", "en-US": "Network settings" },
  policyWarnings: {
    "zh-CN": "{count} 项策略提醒",
    "en-US": "{count} policy warnings",
  },
  publishedVersion: { "zh-CN": "已发布版本", "en-US": "Published version" },
  configDraft: { "zh-CN": "配置草稿", "en-US": "Draft version" },
  tunActualStatus: { "zh-CN": "TUN 实际状态", "en-US": "TUN status" },
  tunActiveLadder: { "zh-CN": "运行中 · ladder0", "en-US": "Active · ladder0" },
  closedState: { "zh-CN": "已关闭", "en-US": "Disabled" },
  localMixedProxy: { "zh-CN": "本机混合代理", "en-US": "Local mixed proxy" },
  lanSharing: { "zh-CN": "局域网共享", "en-US": "LAN sharing" },
  dnsLabel: { "zh-CN": "DNS", "en-US": "DNS" },
  systemDefault: { "zh-CN": "系统默认", "en-US": "System default" },
  totalTraffic: { "zh-CN": "累计下载 / 上传", "en-US": "Total down / up" },
  importedWithReport: {
    "zh-CN": "已导入 {imported} 个节点，跳过 {skipped} 个，发布后生效",
    "en-US": "Imported {imported} nodes, skipped {skipped}. Publish to apply.",
  },
  importedSaved: {
    "zh-CN": "已导入，发布后生效",
    "en-US": "Imported. Publish to apply.",
  },
  precheckFailed: { "zh-CN": "预检失败", "en-US": "Policy validation failed" },
  inspectPermissionRequired: {
    "zh-CN": "需要连接诊断权限",
    "en-US": "Connection inspection permission is required",
  },
  draftSaved: {
    "zh-CN": "草稿已保存，发布后生效",
    "en-US": "Draft saved. Publish to apply.",
  },
  ruleSetRefreshed: {
    "zh-CN": "已更新草稿，未发布",
    "en-US": "Draft updated (unpublished)",
  },
  ruleSetSaved: {
    "zh-CN": "规则集已保存到草稿",
    "en-US": "Rule set saved to draft",
  },
  presetMissingProxy: {
    "zh-CN": "请先添加可用代理并选择所需规则集",
    "en-US": "Add an available proxy and select a rule set first",
  },
  importIncomplete: {
    "zh-CN": "请填写完整的导入信息",
    "en-US": "Complete all required import fields",
  },
  appBindingIncomplete: {
    "zh-CN": "请选择应用并填写名称",
    "en-US": "Select an application and enter its name",
  },
  ruleNameRequired: {
    "zh-CN": "请填写策略名称",
    "en-US": "Enter a policy rule name",
  },
});

const engines = ref<Engine[]>([]);
watch(
  () => [
    page.value,
    state.value?.version,
    state.value?.runtime.activeVersion,
    state.value?.runtime.running,
  ],
  async () => {
    if (page.value === "设置")
      engines.value = await callJson<Engine[]>(props.client, "GET", "/engines").catch(() => []);
  },
);

const batch = useLadderBatch(props.client, state, execute, reload, (text) => {
  void feedback.tip.success(text);
});
const batchSelection = ref(new Set<string>());
const customSets = ref(false);
const collapsed = ref(false),
  flow = ref(false),
  groups = ref(false),
  search = ref(""),
  filter = ref("全部状态"),
  path = ref(""),
  editor = ref<Editor>(),
  editIndex = ref(-1),
  target = ref(""),
  lines = ref<string[]>([]);
const reportId = ref("");
const scheduleOpen = ref(false);
const lastNonSettingsPage = ref<Exclude<Page, "设置">>("概览");

const activePage = computed<string>({
  get: () => page.value,
  set: (next) => {
    page.value = next as Page;
  },
});

const navItems = computed<readonly AppNavItem[]>(() => {
  const groupFor = (name: Page): string | undefined => {
    if (["应用分流", "虚拟网卡", "分流策略", "规则集", "DNS 管理"].includes(name)) {
      return uiText("groupTraffic");
    }
    if (["代理节点", "订阅"].includes(name)) {
      return uiText("groupProxy");
    }
    if (["实时连接", "分流测试", "日志"].includes(name)) {
      return uiText("groupDiagnostics");
    }
    return undefined;
  };
  const items: AppNavItem[] = navigation.map((item) => ({
    id: item.name,
    label: uiText(item.key),
    icon: item.iconName,
    group: groupFor(item.name),
    hidden: (item.name === "实时连接" || item.name === "日志") && !access.value.inspect,
  }));
  items.push({
    id: "设置",
    label: uiText("navSettings"),
    icon: "lucide:settings",
    group: uiText("groupSystem"),
    hidden: page.value !== "设置",
  });
  return items;
});

const pageTitle = computed(() => {
  if (page.value === "设置") return uiText("navSettings");
  const matched = navigation.find((item) => item.name === page.value);
  return matched ? uiText(matched.key) : page.value;
});

const filterOptions = computed(() => [
  { value: "全部状态", label: uiText("filterAll") },
  { value: "运行中", label: uiText("filterRunning") },
  { value: "已停止", label: uiText("filterStopped") },
  { value: "已配置", label: uiText("filterConfigured") },
  { value: "未配置", label: uiText("filterUnconfigured") },
]);

watch(
  page,
  (next) => {
    if (next !== "设置") lastNonSettingsPage.value = next;
  },
  { immediate: true },
);
useWindowSettings(props.client, {
  enabled: () => Boolean(state.value && active.value),
  active: () => page.value === "设置",
  label: () => uiText("navSettings"),
  onTrigger: () => {
    page.value = page.value === "设置" ? lastNonSettingsPage.value : "设置";
  },
});

const reportSubscription = computed(() =>
  state.value?.subscriptions.find((x) => x.id === reportId.value),
);

function acceptImport(next: LadderState, previous: LadderState, id: string) {
  const source = next.subscriptions.find((x) =>
    id ? x.id === id : !previous.subscriptions.some((old) => old.id === x.id),
  );
  accept(next);
  const report = source?.report;
  void feedback.tip.success(
    report
      ? uiText("importedWithReport", {
          imported: report.imported,
          skipped: report.skipped.length,
        })
      : uiText("importedSaved"),
  );
  reportId.value = source && report?.skipped.length ? source.id : "";
}

const intervalKey = "mistyberry:ladder:rate-minutes";
const rateMinutes = ref(defaultMinutes);
let minutesChosen = false;
void props.client.storage
  .get<string>(intervalKey)
  .then((entry) => {
    const saved = Number(entry?.value);
    if (!minutesChosen && validMinutes(saved)) rateMinutes.value = saved;
  })
  .catch(() => undefined);
function setMinutes(minutes: number) {
  if (!validMinutes(minutes)) return;
  minutesChosen = true;
  rateMinutes.value = minutes;
  void props.client.storage
    .set(intervalKey, String(minutes), { ttlMs: null })
    .catch(() => undefined);
}

const key = "mistyberry:ladder:view";
let flowHydrated = false;
void props.client.storage
  .get<string>(key)
  .then((entry) => {
    if (!flowHydrated && entry?.value) flow.value = entry.value === "flow";
  })
  .catch(() => undefined);
watch(flow, (v) => {
  flowHydrated = true;
  void props.client.storage.set(key, v ? "flow" : "list", { ttlMs: null }).catch(() => undefined);
});

const active = computed(() => state.value?.runtime);
const visible = computed(() =>
  apps.value.filter((a) => {
    const running = !!(a.count || a.processes);
    return (
      (a.name + " " + a.path).toLowerCase().includes(search.value.trim().toLowerCase()) &&
      (filter.value === "全部状态" ||
        (filter.value === "运行中" && running) ||
        (filter.value === "已停止" && !running) ||
        (filter.value === "已配置" && a.binding) ||
        (filter.value === "未配置" && !a.binding))
    );
  }),
);
const selected = computed(
  () => visible.value.find((a) => a.path === path.value) ?? visible.value[0],
);
const graphApps = computed(() =>
  search.value || filter.value !== "全部状态"
    ? visible.value
    : visible.value.filter((a) => a.count || a.binding || a.path === selected.value?.path),
);

watch(
  () => active.value?.message,
  (message, previous) => {
    if (message && message !== previous) {
      void feedback.tip.error(message);
    }
  },
);

const changed = computed(
  () => active.value?.running && active.value.activeVersion !== state.value?.version,
);
const gridTitle = computed(() =>
  page.value === "代理节点" && groups.value ? "代理组" : page.value,
);
const batchOptions = computed(() =>
  batch.options(gridTitle.value, busy.value, access.value.manage),
);
watch([gridTitle, search], () => batchSelection.value.clear());

const nodeLocation = useNodeLocations(
  () => (page.value === "代理节点" || page.value === "日志" ? state.value?.nodes : undefined),
  () => callJson<NodeLocations>(props.client, "GET", "/nodes/locations"),
);

const primary = computed<Editor | undefined>(() => {
  switch (page.value) {
    case "应用分流":
      return "添加应用";
    case "代理节点":
      return groups.value ? "代理组" : "导入节点";
    case "规则集":
      return customSets.value ? "编辑规则集" : undefined;
    case "分流策略":
      return "编辑策略";
    case "订阅":
      return "添加订阅";
    case "设置":
      return "网络设置";
    default:
      return undefined;
  }
});

const primaryLabel = computed(() => {
  switch (primary.value) {
    case "添加应用":
      return uiText("actionAddApp");
    case "代理组":
      return uiText("actionAddGroup");
    case "导入节点":
      return uiText("actionImportNodes");
    case "编辑规则集":
      return uiText("actionNewRuleSet");
    case "编辑策略":
      return uiText("actionAddPolicy");
    case "添加订阅":
      return uiText("actionAddSubscription");
    case "网络设置":
      return uiText("actionNetworkSettings");
    default:
      return "";
  }
});

const initial = ref(probe()),
  validation = ref<LadderEvaluation>();
function simulate(input: LadderProbe) {
  initial.value = input;
  page.value = "分流测试";
}
watch(
  [page, () => state.value?.version],
  async () => {
    const s = state.value;
    validation.value = undefined;
    if (!s || page.value !== "分流策略") return;
    try {
      const data = await api.validate({ version: s.version, policy: s.policy });
      if (s.version === state.value?.version) validation.value = data;
    } catch (e) {
      void feedback.notifyError(e, uiText("precheckFailed"));
    }
  },
  { immediate: true },
);

function adjacent(policy: LadderPolicy, index: number, increment: number) {
  const rule = policy.rules[index];
  if (!rule) return -1;
  for (let i = index + increment; i >= 0 && i < policy.rules.length; i += increment) {
    if (layer(policy.rules[i]!) === layer(rule)) return i;
  }
  return -1;
}

const entries = computed<PolicyEntry[]>(() => {
  const s = state.value;
  if (!s) return [];
  const actions = (...names: string[]) => (access.value.manage ? names : []);
  let rows: PolicyEntry[] = [];
  switch (page.value) {
    case "分流策略":
      rows = s.policy.rules.map((r, index) => ({
        id: String(index),
        index,
        name: r.name,
        priority: layer(r),
        detail: r.conditions
          .map(
            (c) =>
              (c.negate ? "非 " : "") +
              c.kind +
              " " +
              (s.policy.sets?.find((x) => x.id === c.value)?.name ?? c.value),
          )
          .join(r.matchAll ? " 且 " : " 或 "),
        status: r.enabled ? label(r.outbound) : "已禁用",
        actions: [
          "测试",
          ...actions(
            "编辑",
            "复制",
            r.enabled ? "禁用" : "启用",
            ...(adjacent(s.policy, index, -1) >= 0 ? ["上移"] : []),
            ...(adjacent(s.policy, index, 1) >= 0 ? ["下移"] : []),
            "移除",
          ),
        ],
      }));
      if (validation.value) {
        const ordered = rows
          .slice()
          .sort((a, b) => layer(s.policy.rules[a.index]!) - layer(s.policy.rules[b.index]!));
        rows = validation.value.steps.map((step, i) => {
          const fixed = step.layer === 1 || step.layer === 8 || step.id.startsWith("app:");
          const row = fixed ? undefined : ordered.shift();
          return {
            id: "step" + i,
            index: row?.index ?? -1,
            name: step.name,
            priority: step.layer,
            detail: step.detail.split(" · 缺少数据 ")[0] || "其余连接",
            status: step.status === "已停用" ? "已禁用" : label(step.outbound),
            actions: row?.actions ?? [],
          };
        });
      }
      break;
    case "规则集":
      rows = (s.policy.sets ?? []).map((x, index) => {
        const refs = references(s.policy, x.id);
        return {
          id: x.id,
          index,
          name: x.name + " · " + (x.kind === "domain" ? "域名" : "IP"),
          detail:
            (x.remote ? (x.interval ? x.interval + " 小时更新" : "手动订阅") : "本地") +
            " · " +
            formatDesktopDateTime(x.updated, { includeZoneLabel: false }) +
            " · " +
            (refs.length ? "引用 " + refs.join("、") : "未引用"),
          status: x.entries.length + " 项 · +" + x.added + " / −" + x.removed,
          actions: actions(
            "编辑",
            ...(x.remote ? ["刷新规则"] : []),
            ...(!refs.length ? ["移除"] : []),
          ),
        };
      });
      break;
    case "代理节点": {
      const meteredRuntime = s.runtime as typeof s.runtime & { usage?: TrafficUsage };
      rows = groups.value
        ? s.policy.groups.map((g, index) => {
            const traffic = g.members.reduce(
              (acc, id) => {
                const item = nodeTraffic(meteredRuntime, id);
                acc.download += item.download;
                acc.upload += item.upload;
                acc.total += item.total;
                return acc;
              },
              { download: 0, upload: 0, total: 0 },
            );
            return {
              id: g.name,
              index,
              name: g.name,
              detail: g.members.map(label).join("、"),
              traffic,
              trafficTotal: traffic.total,
              status: modes[g.mode],
              actions: actions("编辑", "移除"),
            };
          })
        : s.nodes.map((n, index) => {
            const traffic = nodeTraffic(meteredRuntime, n.id);
            return {
              id: n.id,
              index,
              name: n.name,
              detail:
                (n.reality ? "VLESS + REALITY" : n.protocol) + " · " + n.server + ":" + n.port,
              location: nodeLocation(n.id),
              traffic,
              trafficTotal: traffic.total,
              status: batch.status("nodes", n.id, nodeStatus(n, s)),
              actions: actions(
                ...(s.runtime.running && n.available ? ["测速"] : []),
                "别名",
                "移除",
              ),
            };
          });
      break;
    }
    case "订阅":
      rows = s.subscriptions.map((x, index) => ({
        id: x.id,
        index,
        name: x.name,
        detail:
          formatDesktopDateTime(x.updated, { includeZoneLabel: false }) +
          (x.interval ? " · 每 " + x.interval + " 小时" : " · 手动更新") +
          " " +
          x.traffic,
        status: batch.status(
          "subscriptions",
          x.id,
          s.nodes.filter((n) => n.subscription === x.id && n.available).length + " 个节点",
        ),
        actions: [
          ...(x.report?.skipped.length ? [`跳过 ${x.report.skipped.length} 个`] : []),
          ...actions("更新", "移除"),
        ],
      }));
      break;
    case "实时连接":
      rows = connections.value.map((c, index) => ({
        id: c.id,
        index,
        name: c.path || "未识别进程",
        detail:
          c.network +
          " · " +
          c.target +
          " · " +
          c.rule +
          " · " +
          bytes(c.download + c.upload) +
          " · " +
          c.started,
        status: label(c.outbound),
        actions: ["测试", ...(access.value.network ? ["断开连接"] : [])],
      }));
      break;
  }
  return rows.filter((x) =>
    [
      x.name,
      x.priority && layers[x.priority],
      x.detail,
      x.status,
      x.location?.country,
      x.location?.code,
      x.location?.ip,
    ]
      .join(" ")
      .toLowerCase()
      .includes(search.value.trim().toLowerCase()),
  );
});

const settingsRows = computed<readonly [string, string | number][]>(() => {
  const s = state.value;
  const rt = active.value;
  if (!s || !rt) return [];
  return [
    [
      networkText("engine"),
      !rt.running
        ? networkText("offline")
        : engineName(engines.value.find((item) => item.active)?.id ?? "—"),
    ],
    [networkText("draft"), engineName((s.policy as EnginePolicy).engine ?? "mihomo")],
    [uiText("publishedVersion"), rt.activeVersion || "—"],
    [uiText("configDraft"), s.version],
    [fallbackText("global"), fallbackText(failureMode(s.policy))],
    [uiText("tunActualStatus"), rt.tun ? uiText("tunActiveLadder") : uiText("closedState")],
    [uiText("localMixedProxy"), "127.0.0.1:" + s.policy.settings.mixedPort],
    [uiText("lanSharing"), s.policy.settings.lanCidr || uiText("closedState")],
    [
      uiText("dnsLabel"),
      s.policy.settings.dns
        ? (s.policy.dnsPolicy?.servers.join(" / ") ?? s.policy.settings.resolver)
        : uiText("systemDefault"),
    ],
    [uiText("totalTraffic"), bytes(rt.download) + " / " + bytes(rt.upload)],
  ];
});

function delay(app: Application) {
  const n = app.actual.length === 1 && active.value?.delays[app.actual[0]!];
  return n ? n + " ms" : "—";
}
watch(
  page,
  () => {
    search.value = "";
    filter.value = "全部状态";
    void tick();
  },
  { flush: "sync" },
);

const interfaceRefresh = ref(0);
async function networkAdvice() {
  const devices = await callJson<VirtualInterface[]>(props.client, "GET", "/interfaces").catch(
    () => undefined,
  );
  return interfaceAdvice(devices);
}
function refreshAll() {
  interfaceRefresh.value++;
  void loading.withLoading(() => execute(reload));
}

function open(kind: Editor, index = -1, id = "") {
  editIndex.value = index;
  target.value = id;
  editor.value = kind;
}
function edit(app: Application) {
  path.value = app.path;
  open("更改出口");
}
function inspect(app: Application) {
  if (access.value.inspect) {
    page.value = "实时连接";
    search.value = app.path;
  } else {
    void feedback.tip.warning(uiText("inspectPermissionRequired"));
  }
}
async function save(policy: LadderPolicy) {
  if (!state.value) return;
  const enablingTun = policy.settings.tun && !state.value.policy.settings.tun;
  accept(await api.save({ version: state.value.version, policy }));
  if (enablingTun) {
    const advice = await networkAdvice();
    if (advice) void feedback.tip.warning(advice);
  }
  await feedback.tip.success(uiText("draftSaved"));
}
function setDefault(event: Event) {
  const s = state.value;
  if (!s) return;
  const value = (event.target as HTMLSelectElement).value;
  (event.target as HTMLSelectElement).value = s.policy.settings.outbound;
  void execute(() => save({ ...s.policy, settings: { ...s.policy.settings, outbound: value } }));
}
function publish() {
  if (!state.value) return;
  const version = state.value.version;
  void execute(async () => {
    lines.value = (await api.preview(version)).map((line) => {
      const end = line.lastIndexOf(",");
      return line.slice(0, end + 1) + label(line.slice(end + 1));
    });
    if (state.value?.policy.settings.tun) {
      const advice = await networkAdvice();
      if (advice) lines.value.unshift(advice, "");
    }
    open("发布配置");
  });
}
function action(name: string, row: Entry) {
  const s = state.value;
  if (!s) return;
  const { id, index } = row;
  if (page.value === "订阅" && name.startsWith("跳过 ")) {
    reportId.value = id;
    return;
  }
  if (name === "测试") {
    if (page.value === "分流策略") simulate(ruleProbe(s.policy.rules[index]!));
    else {
      const c = connections.value[index]!,
        at = c.target.lastIndexOf(":"),
        addr = c.target.slice(0, at).replace(/^\[|\]$/g, "");
      const ip = addr.includes(":") || /^\d+(\.\d+){3}$/.test(addr);
      simulate({
        ...probe(c.path, ip ? "" : addr, ip ? addr : ""),
        port: Number(c.target.slice(at + 1)),
        network: c.network.toUpperCase(),
      });
    }
    return;
  }
  if (name === "刷新规则") {
    void execute(async () => {
      accept(await api.refreshSet({ id, version: s.version }));
      await feedback.tip.success(uiText("ruleSetRefreshed"));
    });
    return;
  }
  if (name === "移除" || name === "断开连接") {
    open(name, index, id);
    return;
  }
  if (name === "编辑") {
    open(
      page.value === "规则集" ? "编辑规则集" : page.value === "分流策略" ? "编辑策略" : "代理组",
      index,
    );
    return;
  }
  if (name === "别名") {
    open("节点别名", index, id);
    return;
  }
  if (name === "更新" || name === "测速") {
    batch.run(name === "测速" ? "nodes" : "subscriptions", [id]);
    return;
  }
  void execute(async () => {
    const policy = structuredClone(s.policy);
    const rule = policy.rules[index];
    if (!rule) return;
    if (name === "上移" || name === "下移") {
      const dest = adjacent(policy, index, name === "下移" ? 1 : -1);
      if (dest < 0) return;
      policy.rules[index] = policy.rules[dest]!;
      policy.rules[dest] = rule;
    } else if (name === "复制")
      policy.rules.splice(index + 1, 0, {
        ...rule,
        id: createFallbackUuid(),
        name: rule.name + " 副本",
        enabled: false,
      });
    else rule.enabled = !rule.enabled;
    await save(policy);
  });
}

async function submit(
  draft: Parameters<NonNullable<InstanceType<typeof LadderEditor>["$props"]["onSubmit"]>>[0],
) {
  const s = state.value;
  if (!s || !draft) return;
  const ok = await execute(async () => {
    const { policy, binding, rule, group } = draft;
    switch (editor.value) {
      case "发布配置":
        await control("apply");
        return;
      case "暂停代理":
        await control("stop");
        return;
      case "断开连接":
        await elevated(() => api.disconnect(target.value));
        return;
      case "选择预设":
        if (
          !policy.settings.outbound ||
          (draft.mode === "仅指定代理" && (!draft.collection || !draft.proxy))
        )
          throw new Error(uiText("presetMissingProxy"));
        break;
      case "编辑规则集":
        accept(await api.importSet({ ...draft.set, version: s.version }));
        await feedback.tip.success(uiText("ruleSetSaved"));
        return;
      case "移除":
        if (page.value === "规则集") policy.sets?.splice(editIndex.value, 1);
        else if (page.value === "DNS 管理") policy.dnsPolicy?.rules.splice(editIndex.value, 1);
        else if (page.value === "分流策略") policy.rules.splice(editIndex.value, 1);
        else if (page.value === "代理节点" && groups.value)
          policy.groups.splice(editIndex.value, 1);
        else {
          accept(await api.remove({ id: target.value, version: s.version }));
          return;
        }
        break;
      case "节点别名":
        accept(await callJson<LadderState>(props.client, "PUT", "/nodes/alias", draft.alias));
        await feedback.tip.success(nodeText(draft.alias.alias ? "saved" : "restored"));
        return;
      case "导入节点":
      case "添加订阅":
        if (!draft.data || (editor.value === "添加订阅" && !draft.name))
          throw new Error(uiText("importIncomplete"));
        acceptImport(
          await api.importNodes({
            version: s.version,
            data: draft.data,
            name: draft.name,
            subscription: "",
            interval: draft.interval,
          }),
          s,
          "",
        );
        return;
      case "添加应用":
      case "更改出口":
        if (!binding.path || !binding.name) throw new Error(uiText("appBindingIncomplete"));
        policy.bindings = policy.bindings.filter((x) => x.path !== binding.path);
        if (binding.outbound) policy.bindings.push(binding);
        path.value = binding.path;
        break;
      case "代理组":
        policy.groups[editIndex.value < 0 ? policy.groups.length : editIndex.value] = group;
        break;
      case "编辑策略":
        rule.id ||= createFallbackUuid();
        if (!rule.name) throw new Error(uiText("ruleNameRequired"));
        policy.rules[editIndex.value < 0 ? policy.rules.length : editIndex.value] = rule;
        break;
      case "网络设置":
        policy.settings.exclusions = draft.exclusions
          .split("\n")
          .map((x) => x.trim())
          .filter(Boolean);
        break;
    }
    await save(policy);
  });
  if (ok) editor.value = undefined;
}
</script>

<template>
  <main class="ladder">
    <AppSidebarLayout
      v-model="activePage"
      v-model:collapsed="collapsed"
      :items="navItems"
      :loading="loading.visible.value"
      :sidebar-width="204"
      :collapsed-width="52"
      :content-padding="false"
      persistence-key="mistyberry-ladder.sidebar"
    >
      <template #toolbar>
        <div class="bar-cluster row">
          <strong class="bar-status"
            ><span class="dot" :class="{ online: active?.running }" />{{
              active?.running
                ? uiText("statusRunning")
                : active?.installed
                  ? uiText("statusStopped")
                  : retrying
                    ? uiText("statusRetry")
                    : uiText("statusNotReady")
            }}</strong
          >
          <template v-if="state">
            <LadderTunSwitch
              class="bar-tun"
              :model-value="state.policy.settings.tun"
              :disabled="busy || !access.manage"
              :pending="active?.running && state.policy.settings.tun !== active.tun"
              @update:model-value="
                (tun) =>
                  execute(() =>
                    save({
                      ...state!.policy,
                      settings: { ...state!.policy.settings, tun },
                    }),
                  )
              "
            />
            <label class="row bar-exit"
              >{{ uiText("defaultExit")
              }}<select
                :value="state.policy.settings.outbound"
                :disabled="busy || !access.manage"
                @change="setDefault"
              >
                <option v-for="o in choices" :key="o.value" :value="o.value">{{ o.label }}</option>
              </select></label
            >
          </template>
          <small v-if="state" class="draft-label"
            >{{ uiText("draftVersion", { version: state.version }) }} ·
            {{
              active?.running
                ? uiText("runningVersion", { version: active.activeVersion })
                : uiText("notRunning")
            }}</small
          >
        </div>
        <div class="bar-actions row push">
          <button
            type="button"
            class="plain"
            :aria-label="uiText('refresh')"
            :title="uiText('refresh')"
            :disabled="busy"
            @click="refreshAll"
          >
            <RefreshCw :size="16" />
          </button>
          <button
            v-if="access.network && active?.installed && (!active.running || changed)"
            type="button"
            :disabled="busy || !!active.pending"
            class="button primary"
            @click="publish"
          >
            <Play :size="14" />{{ uiText(changed ? "publishConfig" : "startProxy") }}
          </button>
          <button
            v-if="active?.running && access.network"
            type="button"
            class="button"
            :disabled="busy || !!active.pending"
            @click="open('暂停代理')"
          >
            <Pause :size="14" />{{ uiText("pauseProxy") }}
          </button>
        </div>
      </template>

      <div class="ladder-stage">
        <section v-if="active?.pending" class="rollback-card row">
          <span class="rollback-card__text">{{
            uiText("pendingRollback", { seconds: remaining || 0 })
          }}</span>
          <div v-if="access.network" class="row push">
            <button
              type="button"
              class="button primary"
              :disabled="busy"
              @click="execute(() => control('confirm'))"
            >
              {{ uiText("confirmKeep") }}
            </button>
            <button
              type="button"
              class="button"
              :disabled="busy"
              @click="execute(() => control('rollback'))"
            >
              {{ uiText("rollbackNow") }}
            </button>
          </div>
        </section>

        <template v-if="state && active">
          <TrafficOverview
            v-if="page === '概览'"
            :runtime="active"
            :points="points"
            :rate-now="rateNow"
            :routes="routes"
            :apps="apps"
            :minutes="rateMinutes"
            @minutes="setMinutes"
            :nodes="state.nodes"
            :label="label"
          />
          <section v-else class="panel main-pane">
            <div class="row toolbar">
              <h2>{{ pageTitle }}</h2>
              <div v-if="page === '规则集'" class="tabs">
                <button type="button" :class="{ chosen: !customSets }" @click="customSets = false">
                  {{ uiText("geoLibrary") }}
                </button>
                <button type="button" :class="{ chosen: customSets }" @click="customSets = true">
                  {{ uiText("customSets") }}
                </button>
              </div>
              <div v-if="page === '应用分流' || page === '代理节点'" class="tabs">
                <template v-if="page === '应用分流'">
                  <button type="button" :class="{ chosen: !flow }" @click="flow = false">
                    {{ uiText("viewList") }}
                  </button>
                  <button type="button" :class="{ chosen: flow }" @click="flow = true">
                    {{ uiText("viewFlow") }}
                  </button>
                </template>
                <template v-else>
                  <button type="button" :class="{ chosen: !groups }" @click="groups = false">
                    {{ uiText("tabNodes") }}
                  </button>
                  <button type="button" :class="{ chosen: groups }" @click="groups = true">
                    {{ uiText("tabGroups") }}
                  </button>
                </template>
              </div>
              <div
                v-if="
                  (page !== '规则集' || customSets) &&
                  !['设置', '日志', 'DNS 管理', '分流测试'].includes(page)
                "
                class="search"
              >
                <Search :size="16" /><input
                  v-model="search"
                  :placeholder="
                    page === '应用分流'
                      ? uiText('searchAppsPlaceholder')
                      : uiText('searchPlaceholder')
                  "
                  :aria-label="uiText('searchPlaceholder')"
                />
              </div>
              <select
                v-if="page === '应用分流'"
                v-model="filter"
                :aria-label="uiText('filterLabel')"
              >
                <option v-for="s in filterOptions" :key="s.value" :value="s.value">
                  {{ s.label }}
                </option>
              </select>
              <button
                v-if="page === '应用分流' && selected"
                type="button"
                class="text-action"
                @click="simulate(probe(selected.path))"
              >
                {{ uiText("testRouting") }}
              </button>
              <small v-if="page === '分流测试'">{{ uiText("offlineSimulation") }}</small>
              <button
                v-if="page === '设置'"
                type="button"
                class="button"
                @click="scheduleOpen = true"
              >
                <CalendarClock :size="14" />{{ uiText("scheduleButton") }}
              </button>
              <button
                v-if="page === '设置'"
                type="button"
                class="button"
                @click="page = lastNonSettingsPage"
              >
                {{ uiText("backButton") }}
              </button>
              <template v-if="page === '分流策略'">
                <span class="policy-default" :title="label(state.policy.settings.outbound)"
                  >{{ uiText("defaultExit") }} ·
                  <strong>{{ label(state.policy.settings.outbound) }}</strong></span
                >
                <button type="button" class="text-action push" @click="simulate(probe())">
                  {{ uiText("testRouting") }}
                </button>
                <button v-if="access.manage" type="button" class="button" @click="open('选择预设')">
                  {{ uiText("choosePreset") }}
                </button>
              </template>
              <LadderBatchBar
                v-if="batchOptions"
                :batch="batchOptions"
                :selected="batchSelection"
                @run="batch.run(batchOptions.kind, $event)"
              />
              <button
                v-if="access.manage && primary"
                type="button"
                class="button primary"
                :class="{ push: !batchOptions && page !== '分流策略' }"
                :disabled="busy"
                @click="open(primary)"
              >
                <Plus v-if="page !== '设置'" :size="16" />{{ primaryLabel }}
              </button>
            </div>
            <LadderHealth v-if="page === '代理节点'" :state="state" />
            <template v-if="page === '分流策略'">
              <details v-if="validation?.warnings.length" class="issues">
                <summary>
                  {{ uiText("policyWarnings", { count: validation.warnings.length }) }}
                </summary>
                <div v-for="(w, i) in validation.warnings" :key="i">{{ w }}</div>
              </details>
            </template>
            <LadderInterfaces
              v-if="page === '虚拟网卡'"
              :client="props.client"
              :state="state"
              :search="search"
              :choices="choices"
              :refresh="interfaceRefresh"
              :manage="access.manage"
              :busy="busy"
              :execute="execute"
              :save="save"
              @settings="page = '设置'"
            />
            <LadderGeo
              v-else-if="page === '规则集' && !customSets"
              :elevated="elevated"
              :client="props.client"
              :state="state"
              :choices="choices"
              :busy="busy"
              :execute="execute"
              :restart="() => control('apply')"
              @settings="page = '设置'"
              @error="feedback.tip.error($event)"
              @saved="
                accept($event);
                void feedback.tip.success(uiText('geoSaved'));
              "
            />
            <LadderProbeView
              v-else-if="page === '分流测试'"
              :initial="initial"
              :apps="apps"
              :state="state"
              :api="api"
              :label="label"
              :busy="busy"
              :execute="execute"
            />
            <LadderDnsView
              v-else-if="page === 'DNS 管理'"
              :client="props.client"
              :state="state"
              :api="api"
              :choices="choices"
              :busy="busy"
              :execute="execute"
              :elevated="elevated"
              :manage="access.manage"
              :network="access.network"
              @edit="(i) => open(i === -1 ? '配置 DNS' : '解析规则', i)"
              @remove="(i) => open('移除', i)"
            />
            <FlowView
              v-else-if="page === '应用分流' && flow"
              :items="graphApps"
              :rates="routes"
              :selected="selected"
              :default-exit="state.policy.settings.outbound"
              :label="label"
              :delays="active.delays"
              :manage="access.manage"
              @select="path = $event.path"
              @edit="edit"
            />
            <Applications
              v-else-if="page === '应用分流'"
              :items="visible"
              :policy="state.policy"
              :filter="search + filter"
              :label="label"
              :delay="delay"
              :manage="access.manage"
              @select="path = $event.path"
              @edit="edit"
              @inspect="inspect"
            />
            <div v-else-if="page === '设置'" class="settings">
              <LadderGeo
                manage
                :client="props.client"
                :state="state"
                :choices="choices"
                :busy="busy"
                :execute="execute"
                :elevated="elevated"
                :restart="() => control('apply')"
                @feedback="feedback.tip.success($event)"
                @error="feedback.tip.error($event)"
                @saved="
                  accept($event);
                  if (!active.running) void feedback.tip.success(uiText('geoSaved'));
                "
              />
              <div v-for="pair in settingsRows" :key="pair[0]">
                <strong>{{ pair[0] }}</strong
                ><span>{{ pair[1] }}</span>
              </div>
            </div>
            <LadderLogView
              v-else-if="page === '日志' && access.inspect"
              :client="props.client"
              :running="active.running"
              :events="logs"
              :label="label"
              :node-location="nodeLocation"
            />
            <LadderPolicyTable
              v-else-if="page === '分流策略'"
              :items="entries"
              :filter="search"
              @action="action"
            />
            <DataGrid
              v-else
              :key="gridTitle"
              :title="gridTitle"
              :filter="search"
              :items="entries"
              v-model:selection="batchSelection"
              :batch="batchOptions"
              @action="action"
            />
          </section>
        </template>
      </div>
    </AppSidebarLayout>

    <template v-if="state && active">
      <SubscriptionReport
        v-if="!editor && reportSubscription"
        :subscription="reportSubscription"
        @close="reportId = ''"
      />
      <RefreshScheduleModal
        :client="props.client"
        :open="scheduleOpen"
        :api="api"
        :can-manage="access.manage"
        @close="scheduleOpen = false"
        @saved="feedback.tip.success($event)"
      />
      <LadderEditor
        v-if="editor"
        :client="props.client"
        :engines="engines"
        :node-location="nodeLocation"
        :kind="editor"
        :path="editor === '更改出口' ? (selected?.path ?? '') : ''"
        :app="editor === '更改出口' ? (selected?.name ?? '') : ''"
        :choices="choices"
        :state="state"
        :index="editIndex"
        :target="label(target)"
        :lines="lines"
        :busy="busy"
        @close="editor = undefined"
        @submit="submit"
      />
    </template>
  </main>
</template>
