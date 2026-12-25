<script setup lang="ts">
import { formatDesktopDateTime } from "@harbor/desktop-sdk/ui/dateTime";
import { computed, ref, watch } from "vue";
import { useWindowSettings } from "@harbor/desktop-sdk/ui/useWindowSettings";
import {
  ArrowDown,
  ArrowUp,
  CalendarClock,
  Pause,
  Play,
  Plus,
  PanelLeft,
  RefreshCw,
  Search,
} from "lucide-vue-next";
import SubscriptionReport from "./components/SubscriptionReport.vue";
import RefreshScheduleModal from "./components/RefreshScheduleModal.vue";
import LadderDnsView from "./components/LadderDnsView.vue";
import LadderProbeView from "./components/LadderProbeView.vue";
import { layer, layers, probe, references, ruleProbe } from "./policy";
import type { LadderState, LadderPolicy, LadderProbe, LadderEvaluation } from "@harbor/desktop-sdk";
import { navigation, modes } from "./definitions/constants";
import type { Application, Client, Editor, Page } from "./definitions/types";
import { useLadder } from "./api";
import { bytes } from "./telemetry";
import Trend from "./components/TrafficTrend.vue";
import FlowView from "./components/FlowView.vue";
import Applications from "./components/LadderApplications.vue";
import LadderEditor from "./components/LadderEditor.vue";
import DataGrid, { type Entry } from "./components/DataGrid.vue";
const props = defineProps<{ client: Client }>();
const {
  api,
  state,
  page,
  access,
  busy,
  info,
  error,
  remaining,
  label,
  apps,
  choices,
  points,
  execute,
  control,
  accept,
  elevated,
  reload,
  logs,
  connections,
  tick,
} = useLadder(props.client);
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
  label: "设置",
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
  info.value = report
    ? `已导入 ${report.imported} 个节点，跳过 ${report.skipped.length} 个，发布后生效`
    : "已导入，发布后生效";
  reportId.value = source && report?.skipped.length ? source.id : "";
}
const key = "harbor:ladder:view";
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
const items = computed(() =>
  page.value === "概览" ? apps.value.filter((a) => a.binding || a.count) : visible.value,
);
const selected = computed(() => items.value.find((a) => a.path === path.value) ?? items.value[0]);
const graphApps = computed(() =>
  search.value || filter.value !== "全部状态"
    ? items.value
    : items.value.filter((a) => a.count || a.binding || a.path === selected.value?.path),
);
const down = computed(() => points.value.map((p) => p.down)),
  up = computed(() => points.value.map((p) => p.up));
const changed = computed(
  () => active.value?.running && active.value.activeVersion !== state.value?.version,
);
const gridTitle = computed(() =>
  page.value === "代理节点" && groups.value ? "代理组" : page.value,
);
const primary = computed<Editor | undefined>(() => {
  switch (page.value) {
    case "概览":
    case "应用分流":
      return "添加应用";
    case "代理节点":
      return groups.value ? "代理组" : "导入节点";
    case "规则集":
      return "编辑规则集";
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
      error.value = e instanceof Error ? e.message : "预检失败";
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
const entries = computed<Entry[]>(() => {
  const s = state.value;
  if (!s) return [];
  const actions = (...names: string[]) => (access.value.manage ? names : []);
  let rows: Entry[] = [];
  switch (page.value) {
    case "分流策略":
      rows = s.policy.rules.map((r, index) => ({
        id: String(index),
        index,
        name: r.name,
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
            name: step.layer + " · " + step.name,
            detail:
              layers[step.layer] + " · " + (step.detail.split(" · 缺少数据 ")[0] || "其余连接"),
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
    case "代理节点":
      rows = groups.value
        ? s.policy.groups.map((g, index) => ({
            id: g.name,
            index,
            name: g.name,
            detail: g.members.map(label).join("、"),
            status: modes[g.mode],
            actions: actions("编辑", "移除"),
          }))
        : s.nodes.map((n, index) => ({
            id: n.id,
            index,
            name: n.name,
            detail: (n.reality ? "VLESS + REALITY" : n.protocol) + " · " + n.server + ":" + n.port,
            status: !n.available
              ? "已失效"
              : s.runtime.delays[n.id]
                ? s.runtime.delays[n.id] + " ms"
                : "未测速",
            actions: actions(...(s.runtime.running ? ["测速"] : []), "移除"),
          }));
      break;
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
        status: s.nodes.filter((n) => n.subscription === x.id && n.available).length + " 个节点",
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
    (x.name + " " + x.detail + " " + x.status)
      .toLowerCase()
      .includes(search.value.trim().toLowerCase()),
  );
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
function open(kind: Editor, index = -1, id = "") {
  editIndex.value = index;
  target.value = id;
  error.value = "";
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
  } else error.value = "需要连接诊断权限";
}
async function save(policy: LadderPolicy) {
  if (!state.value) return;
  accept(await api.save({ version: state.value.version, policy }));
  info.value = "草稿已保存，发布后生效";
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
      info.value = "已更新草稿，未发布";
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
  void execute(async () => {
    if (name === "更新") {
      acceptImport(
        await api.importNodes({
          subscription: id,
          name: "",
          data: "",
          interval: 0,
          version: s.version,
        }),
        s,
        id,
      );
      return;
    }
    if (name === "测速") {
      const ms = await api.test(id);
      info.value = row.name + " · " + ms + " ms";
      await reload();
      return;
    }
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
        id: crypto.getRandomValues(new Uint32Array(4)).join("-"),
        name: rule.name + " 副本",
        enabled: false,
      });
    else rule.enabled = !rule.enabled;
    await save(policy);
  });
}
async function submit(draft: Parameters<InstanceType<typeof LadderEditor>["$emit"]>[1]) {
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
          throw new Error("请先添加可用代理并选择所需规则集");
        break;
      case "编辑规则集":
        accept(await api.importSet({ ...draft.set, version: s.version }));
        info.value = "规则集已保存到草稿";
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
      case "导入节点":
      case "添加订阅":
        if (!draft.data || (editor.value === "添加订阅" && !draft.name))
          throw new Error("请填写完整的导入信息");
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
        if (!binding.path || !binding.name) throw new Error("请选择应用并填写名称");
        policy.bindings = policy.bindings.filter((x) => x.path !== binding.path);
        if (binding.outbound) policy.bindings.push(binding);
        path.value = binding.path;
        break;
      case "代理组":
        policy.groups[editIndex.value < 0 ? policy.groups.length : editIndex.value] = group;
        break;
      case "编辑策略":
        rule.id ||= crypto.getRandomValues(new Uint32Array(4)).join("-");
        if (!rule.name) throw new Error("请填写策略名称");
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
  <main class="ladder" :class="{ collapsed }">
    <nav>
      <button class="collapse" aria-label="切换导航" @click="collapsed = !collapsed">
        <PanelLeft :size="17" />
      </button>
      <template v-for="n in navigation" :key="n.name">
        <small
          v-if="
            !collapsed &&
            ['应用分流', '代理节点', '实时连接'].includes(n.name) &&
            (n.name !== '实时连接' || access.inspect)
          "
          class="nav-group"
          >{{
            n.name === "应用分流" ? "流量管理" : n.name === "代理节点" ? "代理管理" : "监控诊断"
          }}</small
        >
        <button
          v-if="!['实时连接', '日志'].includes(n.name) || access.inspect"
          :aria-label="n.name"
          :class="{
            current: page === n.name,
          }"
          @click="page = n.name"
        >
          <component :is="n.icon" :size="19" /><span>{{ n.name }}</span>
        </button>
      </template>
    </nav>
    <section class="workspace">
      <header class="bar row">
        <strong
          ><span class="dot" :class="{ online: active?.running }" />{{
            active?.running ? "运行中" : active?.installed ? "已停止" : "未就绪"
          }}</strong
        >
        <template v-if="state">
          <label class="check"
            ><input
              type="checkbox"
              :checked="state.policy.settings.tun"
              :disabled="busy || !access.manage"
              @click.prevent="
                execute(() =>
                  save({
                    ...state!.policy,
                    settings: { ...state!.policy.settings, tun: !state!.policy.settings.tun },
                  }),
                )
              "
            />TUN 模式{{
              active?.running && state.policy.settings.tun !== active.tun ? "（待发布）" : ""
            }}</label
          >
          <label class="row"
            >默认出口<select
              :value="state.policy.settings.outbound"
              :disabled="busy || !access.manage"
              @change="setDefault"
            >
              <option v-for="o in choices" :key="o.value" :value="o.value">{{ o.label }}</option>
            </select></label
          >
        </template>
        <small v-if="state" class="draft-label"
          >草稿 v{{ state.version }} ·
          {{ active?.running ? "运行 v" + active.activeVersion : "未运行" }}</small
        >
        <button class="plain push" aria-label="刷新" @click="execute(reload)">
          <RefreshCw :size="16" />
        </button>
        <button
          v-if="access.network && active?.installed && (!active.running || changed)"
          :disabled="busy || !!active.pending"
          class="button primary"
          @click="publish"
        >
          <Play :size="14" />{{ changed ? "发布配置" : "启动代理" }}
        </button>
        <button
          v-if="active?.running && access.network"
          class="button"
          :disabled="busy || !!active.pending"
          @click="open('暂停代理')"
        >
          <Pause :size="14" />暂停代理
        </button>
      </header>
      <div v-if="active?.pending" class="banner warn row">
        网络已变更，{{ remaining || 0 }} 秒后自动回滚
        <template v-if="access.network"
          ><button
            class="button primary push"
            :disabled="busy"
            @click="execute(() => control('confirm'))"
          >
            确认保留</button
          ><button class="button" :disabled="busy" @click="execute(() => control('rollback'))">
            立即回滚
          </button></template
        >
      </div>
      <div
        v-if="(error && !editor) || info || active?.message || changed"
        class="banner row"
        :class="{ warn: error || active?.message }"
        role="status"
      >
        {{ error || info || active?.message || "有未发布的更改"
        }}<button v-if="error || info" class="text-action push" @click="info = error = ''">
          关闭
        </button>
      </div>
      <template v-if="state && active">
        <section v-if="page === '概览'" class="panel speed">
          <div class="row">
            <h2>网络速率</h2>
            <span class="legend"><ArrowDown :size="16" />下载 {{ bytes(down.at(-1) ?? 0) }}/s</span
            ><span class="legend upload"
              ><ArrowUp :size="16" />上传 {{ bytes(up.at(-1) ?? 0) }}/s</span
            ><small class="push">最近 60 秒</small>
          </div>
          <Trend :down="down" :up="up" />
        </section>
        <section class="panel main-pane">
          <div class="row toolbar">
            <h2>{{ page === "概览" ? "应用分流" : page }}</h2>
            <div v-if="page === '应用分流' || page === '代理节点'" class="tabs">
              <template v-if="page === '应用分流'"
                ><button :class="{ chosen: !flow }" @click="flow = false">列表</button
                ><button :class="{ chosen: flow }" @click="flow = true">流向图</button></template
              >
              <template v-else
                ><button :class="{ chosen: !groups }" @click="groups = false">节点</button
                ><button :class="{ chosen: groups }" @click="groups = true">
                  代理组
                </button></template
              >
            </div>
            <div
              v-if="!['概览', '设置', '日志', 'DNS 管理', '分流测试'].includes(page)"
              class="search"
            >
              <Search :size="15" /><input
                v-model="search"
                :placeholder="page === '应用分流' ? '搜索应用或可执行路径' : '搜索'"
                aria-label="搜索"
              />
            </div>
            <select v-if="page === '应用分流'" v-model="filter" aria-label="筛选">
              <option v-for="s in ['全部状态', '运行中', '已停止', '已配置', '未配置']" :key="s">
                {{ s }}
              </option>
            </select>
            <button
              v-if="page === '应用分流' && selected"
              class="text-action"
              @click="simulate(probe(selected.path))"
            >
              测试分流
            </button>
            <small v-if="page === '分流测试'">离线模拟 · 不建立连接</small>
            <button
              v-if="page === '设置'"
              type="button"
              class="button"
              @click="scheduleOpen = true"
            >
              <CalendarClock :size="14" />订阅自动刷新计划
            </button>
            <button
              v-if="page === '设置'"
              type="button"
              class="button"
              @click="page = lastNonSettingsPage"
            >
              返回
            </button>
            <button
              v-if="access.manage && primary"
              class="button primary push"
              :disabled="busy"
              @click="open(primary)"
            >
              <Plus v-if="page !== '设置'" :size="16" />{{
                primary === "编辑规则集"
                  ? "新建规则集"
                  : primary === "编辑策略"
                    ? "添加策略"
                    : primary === "代理组"
                      ? "添加代理组"
                      : primary
              }}
            </button>
          </div>
          <template v-if="page === '分流策略'">
            <div class="row subbar">
              <strong>默认出口 · {{ label(state.policy.settings.outbound) }}</strong>
              <small>目标优先</small>
              <button class="text-action push" @click="simulate(probe())">测试分流</button>
              <button v-if="access.manage" class="button" @click="open('选择预设')">
                选择预设
              </button>
            </div>
            <details v-if="validation?.warnings.length" class="issues">
              <summary>{{ validation.warnings.length }} 项策略提醒</summary>
              <div v-for="(w, i) in validation.warnings" :key="i">{{ w }}</div>
            </details>
          </template>
          <LadderProbeView
            v-if="page === '分流测试'"
            :initial="initial"
            :state="state"
            :api="api"
            :label="label"
            :busy="busy"
            :execute="execute"
          />
          <LadderDnsView
            v-else-if="page === 'DNS 管理'"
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
            :selected="selected"
            :default-exit="state.policy.settings.outbound"
            :label="label"
            :delays="active.delays"
            :manage="access.manage"
            @select="path = $event.path"
            @edit="edit"
          />
          <Applications
            v-else-if="page === '概览' || page === '应用分流'"
            :key="page"
            :items="items"
            :summary="page === '概览'"
            :selected="selected"
            :filter="search + filter"
            :label="label"
            :delay="delay"
            :manage="access.manage"
            @select="
              page = '应用分流';
              path = $event.path;
            "
            @edit="edit"
            @inspect="inspect"
          />
          <div v-else-if="page === '设置'" class="settings">
            <div
              v-for="pair in [
                ['代理内核', active.installed ? 'Mihomo' : '未安装'],
                ['已发布版本', active.activeVersion || '—'],
                ['配置草稿', state.version],
                ['TUN 实际状态', active.tun ? '运行中 · ladder0' : '已关闭'],
                ['本机混合代理', '127.0.0.1:' + state.policy.settings.mixedPort],
                ['局域网共享', state.policy.settings.lanCidr || '已关闭'],
                ['GNOME 同步', state.policy.settings.desktopProxy ? '已请求同步' : '已关闭'],
                [
                  'DNS',
                  state.policy.settings.dns
                    ? (state.policy.dnsPolicy?.servers.join(' / ') ??
                      state.policy.settings.resolver)
                    : '系统默认',
                ],
                ['累计下载 / 上传', bytes(active.download) + ' / ' + bytes(active.upload)],
              ]"
              :key="pair[0]"
            >
              <strong>{{ pair[0] }}</strong
              ><span>{{ pair[1] }}</span>
            </div>
          </div>
          <pre v-else-if="page === '日志'">{{ logs.join("\n") || "暂无运行记录" }}</pre>
          <DataGrid
            v-else
            :key="gridTitle"
            :title="gridTitle"
            :filter="search"
            :items="entries"
            @action="action"
          />
        </section>
        <SubscriptionReport
          v-if="!editor && reportSubscription"
          :subscription="reportSubscription"
          @close="reportId = ''"
        />
        <RefreshScheduleModal
          :open="scheduleOpen"
          :api="api"
          :can-manage="access.manage"
          @close="scheduleOpen = false"
          @saved="info = $event"
        />
        <LadderEditor
          v-if="editor"
          :kind="editor"
          :path="editor === '更改出口' ? (selected?.path ?? '') : ''"
          :app="editor === '更改出口' ? (selected?.name ?? '') : ''"
          :choices="choices"
          :state="state"
          :index="editIndex"
          :target="label(target)"
          :lines="lines"
          :busy="busy"
          :error="error"
          @close="
            editor = undefined;
            error = '';
          "
          @submit="submit"
        />
      </template>
    </section>
  </main>
</template>
