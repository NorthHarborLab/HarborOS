<script setup lang="ts">
import { computed, ref, shallowRef, onMounted, onBeforeUnmount, watch } from "vue";
import { createTranslator, desktopLocale, type LadderState } from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { Download, RefreshCw, Search, Database } from "lucide-vue-next";
import type { Client, Choice } from "../definitions/types";
import { shouldRestart } from "../network";
import { callJson } from "../api";
import { common, title, single, geoPolicy, missing } from "../geo";

const t = createTranslator({
  settings: { "zh-CN": "前往设置", "en-US": "Open settings" },
  automatic: { "zh-CN": "自动更新地理库", "en-US": "Automatic geo updates" },
  daily: {
    "zh-CN": "每天 04:15（北京时间）检查，有新版时校验并重启 Mihomo。仅更新地理库，保留其他草稿。",
    "en-US":
      "Daily at 04:15 China time. Restarts Mihomo for verified updates. Other draft edits are retained.",
  },
  unavailable: {
    "zh-CN": "宿主尚未启用地理库更新定时器",
    "en-US": "The host update timer is not enabled.",
  },
  enabled: { "zh-CN": "已开启地理库自动更新", "en-US": "Automatic geo updates enabled" },
  disabledAuto: { "zh-CN": "已关闭地理库自动更新", "en-US": "Automatic geo updates disabled" },
  last: { "zh-CN": "上次检查", "en-US": "Last check" },
  updated: { "zh-CN": "已更新并重启", "en-US": "Updated and restarted" },
  deferred: { "zh-CN": "等待已确认的运行配置", "en-US": "Waiting for a confirmed running profile" },
  failed: {
    "zh-CN": "更新失败，已保留原版本",
    "en-US": "Update failed. Previous release retained.",
  },
  rollbackFailed: {
    "zh-CN": "内核恢复失败，请检查宿主服务",
    "en-US": "Recovery failed. Check the host service.",
  },
  local: { "zh-CN": "本地数据版本", "en-US": "Local data version" },
  draft: { "zh-CN": "草稿", "en-US": "Draft" },
  checking: { "zh-CN": "检查中…", "en-US": "Checking…" },
  check: { "zh-CN": "检查更新", "en-US": "Check for updates" },
  remote: { "zh-CN": "GitHub 发布版本", "en-US": "GitHub release" },
  downloading: { "zh-CN": "下载中…", "en-US": "Downloading…" },
  upgrade: { "zh-CN": "下载并重启", "en-US": "Download and restart" },
  download: { "zh-CN": "下载", "en-US": "Download" },
  oneVersion: { "zh-CN": "个本地版本", "en-US": "local version" },
  versions: { "zh-CN": "个本地版本", "en-US": "local versions" },
  verified: { "zh-CN": "SHA-256 已校验", "en-US": "SHA-256 verified" },
  latest: { "zh-CN": "已是最新", "en-US": "Up to date" },
  popular: { "zh-CN": "常用", "en-US": "Common" },
  configured: { "zh-CN": "已配置", "en-US": "Configured" },
  GeoIP: { "zh-CN": "GeoIP", "en-US": "GeoIP" },
  GeoSite: { "zh-CN": "GeoSite", "en-US": "GeoSite" },
  attributes: { "zh-CN": "属性", "en-US": "Attributes" },
  search: { "zh-CN": "搜索全部分类", "en-US": "Search all categories" },
  placeholder: { "zh-CN": "搜索全部分类、服务、属性", "en-US": "Categories, services, attributes" },
  oneEntry: { "zh-CN": "条", "en-US": "entry" },
  entries: { "zh-CN": "条", "en-US": "entries" },
  missing: { "zh-CN": "缺失", "en-US": "Missing" },
  exit: { "zh-CN": "{name} 出口", "en-US": "Outbound for {name}" },
  disabled: { "zh-CN": "未启用", "en-US": "Disabled" },
  direct: { "zh-CN": "直连", "en-US": "Direct" },
  reject: { "zh-CN": "拒绝连接", "en-US": "Block" },
  removed: { "zh-CN": "已失效", "en-US": "Expired" },
  noMatches: { "zh-CN": "没有匹配的分类", "en-US": "No matching categories" },
  empty: { "zh-CN": "暂无已配置的分类", "en-US": "No categories configured" },
  items: { "zh-CN": "项", "en-US": "items" },
  previous: { "zh-CN": "上一页", "en-US": "Previous" },
  next: { "zh-CN": "下一页", "en-US": "Next" },
  absent: {
    "zh-CN": "此版本缺少 {names}，请调整策略或切回原版本。",
    "en-US": "This version lacks {names}. Edit the policy or select the previous version.",
  },
  pending: {
    "zh-CN": "更改尚未保存，发布配置后生效。",
    "en-US": "Save your changes, then publish the configuration to apply them.",
  },
  order: {
    "zh-CN": "在分流策略中调整优先级和组合条件。",
    "en-US": "Edit the routing policy to set priority and combine conditions.",
  },
  preset: { "zh-CN": "填入常用分流", "en-US": "Use presets" },
  restart: { "zh-CN": "更新并重启", "en-US": "Update and restart" },
  caution: {
    "zh-CN": "将发布整个草稿并重启代理。请在 30 秒内确认，否则自动回退。",
    "en-US":
      "Publishes the whole draft and restarts the proxy. Confirm within 30 seconds or it will roll back.",
  },
  save: { "zh-CN": "保存草稿", "en-US": "Save draft" },
  loading: { "zh-CN": "正在加载分类…", "en-US": "Loading categories…" },
  start: { "zh-CN": "从 GitHub 获取规则数据", "en-US": "Get routing data from GitHub" },
  instructions: {
    "zh-CN": "检查更新后选择一个版本下载，即可按地区、站点和属性分流。",
    "en-US": "Check for updates and download a release to route by region, site or attribute.",
  },
  retention: {
    "zh-CN": "下载后选择版本更新，旧版本保留在本地。",
    "en-US": "Select a download to update. Older versions stay on this device.",
  },
  catalogError: {
    "zh-CN": "无法读取该版本的分类，请重新检查数据。",
    "en-US": "Unable to read categories for this version. Check the data and retry.",
  },
  loadError: {
    "zh-CN": "规则库读取失败，请重试。",
    "en-US": "Could not load routing data. Try again.",
  },
  geo_checksum: {
    "zh-CN": "数据格式或 SHA-256 校验失败，原版本已保留",
    "en-US": "Invalid data format or SHA-256 digest. The previous version is still available.",
  },
  geo_save: {
    "zh-CN": "无法保存数据，请检查可用空间与版本是否重复",
    "en-US": "Could not save data. Check free space and whether this version already exists.",
  },
  geo_fetch: {
    "zh-CN": "无法从 GitHub 获取数据，请检查网络或稍后重试",
    "en-US": "Could not fetch data from GitHub. Check your connection or try again later.",
  },
  geo_invalid: {
    "zh-CN": "本地文件缺失或校验失败",
    "en-US": "Local data files are missing or failed verification.",
  },
  geo_missing: {
    "zh-CN": "缺少启用的地理分类",
    "en-US": "The selected version lacks an enabled category.",
  },
});
const number = computed(() => new Intl.NumberFormat(desktopLocale.value));
function failure(code: string) {
  switch (code) {
    case "geo_checksum":
    case "geo_save":
    case "geo_fetch":
    case "geo_missing":
    case "geo_invalid":
      return t(code);
    default:
      return t("loadError");
  }
}

type Release = { tag: string; ip: string; site: string };
type Status = { selected: string; local: Release[]; remote: Release[]; job: string; error: string };
type Schedule = {
  installed: boolean;
  enabled: boolean;
  last: string;
  result: "current" | "deferred" | "failed" | "updated" | "disabled" | "rollbackFailed" | "";
};
const schedule = ref<Schedule>();
const props = defineProps<{
  manage?: boolean;
  elevated: <T>(action: () => Promise<T>) => Promise<T>;
  client: Client;
  state: LadderState;
  choices: Choice[];
  busy: boolean;
  restart: () => Promise<void>;
  execute: (action: () => Promise<void>) => Promise<boolean>;
}>();
const emit = defineEmits<{
  saved: [state: LadderState];
  error: [message: string];
  feedback: [message: string];
  settings: [];
}>();
function toggle() {
  const enabled = !schedule.value?.enabled;
  void props.execute(async () => {
    schedule.value = await props.elevated(() =>
      callJson<Schedule>(props.client, "PUT", "/geodata/auto", { enabled }),
    );
    emit("feedback", t(enabled ? "enabled" : "disabledAuto"));
  });
}
const status = shallowRef<Status>({ selected: "", local: [], remote: [], job: "", error: "" });
const tag = ref("");
const remoteTag = ref("");
const counts = shallowRef<Record<string, number>>({});
const changes = ref<Record<string, string>>({});
const query = ref("");
const scope = ref<keyof typeof groups.value>("popular");
const page = ref(0);
const list = ref<HTMLElement>();
const size = 40;
const error = ref<"catalogError" | "loadError" | "">("");
const loading = ref(false);
watch([error, () => status.value.error], ([problem, jobError]) => {
  if (problem) emit("error", t(problem));
  else if (jobError && props.manage) emit("error", failure(jobError));
});
let timer = 0;
let disposed = false;
const remote = computed(() =>
  status.value.remote.filter((r) => !status.value.local.some((l) => l.tag === r.tag)),
);
const policy = computed(() => geoPolicy(props.state.policy, changes.value));
const absent = computed(() => missing(policy.value, counts.value));
const refs = computed(() => {
  const map = new Map<string, string>();
  for (const rule of policy.value.rules) {
    const id = single(rule);
    if (id && !map.has(id)) map.set(id, rule.enabled ? rule.outbound : "");
  }
  return map;
});
const ids = computed(() => Object.keys(counts.value));
const groups = computed(() => ({
  popular: common.filter((id) => id in counts.value),
  configured: [...refs.value].filter(([, v]) => !!v).map(([id]) => id),
  GeoIP: ids.value.filter((id) => id.startsWith("GEOIP,")),
  GeoSite: ids.value.filter((id) => id.startsWith("GEOSITE,") && !id.includes("@")),
  attributes: ids.value.filter((id) => id.includes("@")),
}));
const exitChoices = computed(() => {
  const nodes = new Map(props.state.nodes.map((node) => [node.id, node]));
  return props.choices.map(({ value, label }) => {
    if (value === "DIRECT") label = t("direct");
    if (value === "REJECT") label = t("reject");
    const node = nodes.get(value);
    if (node && !node.available) label = node.name + " · " + t("removed");
    return { value, label };
  });
});
const searchIndex = computed(() =>
  ids.value.map((id) => ({
    id,
    text: [id, title(id, "zh-CN"), title(id, "en-US")].join(" ").toLowerCase(),
  })),
);
const filtered = computed(() => {
  const key = query.value.trim().toLowerCase();
  if (!key) return groups.value[scope.value];
  return searchIndex.value.filter(({ text }) => text.includes(key)).map(({ id }) => id);
});
const rows = computed(() => filtered.value.slice(page.value * size, (page.value + 1) * size));
const pages = computed(() => Math.max(1, Math.ceil(filtered.value.length / size)));
watch([query, scope, tag], () => {
  page.value = 0;
  list.value?.scrollTo(0, 0);
});
watch(page, () => list.value?.scrollTo(0, 0));
watch(pages, (n) => {
  if (page.value >= n) page.value = n - 1;
});
const restarting = computed(
  () =>
    props.manage && shouldRestart(props.state.runtime.running, status.value.selected, tag.value),
);
const changed = computed(
  () => !!tag.value && (tag.value !== status.value.selected || !!Object.keys(changes.value).length),
);
async function load(version: string) {
  loading.value = true;
  error.value = "";
  try {
    const entries = await callJson<Record<string, number>>(
      props.client,
      "POST",
      "/geodata/catalog",
      { tag: version },
    );
    counts.value = entries;
    tag.value = version;
  } catch {
    error.value = "catalogError";
  } finally {
    loading.value = false;
  }
}
const clean = computed(
  () =>
    !changed.value &&
    !props.state.runtime.pending &&
    props.state.runtime.running &&
    props.state.runtime.activeVersion === props.state.version &&
    !props.busy &&
    !loading.value,
);
let upgrade: { tag: string; version: number } | undefined;
function download() {
  upgrade = clean.value ? { tag: remoteTag.value, version: props.state.version } : undefined;
  void refresh("download");
}
async function refresh(action = "") {
  clearTimeout(timer);
  const requested = action === "download" ? remoteTag.value : "";
  error.value = "";
  try {
    const next = await callJson<Status>(
      props.client,
      action ? "POST" : "GET",
      "/geodata" + (action ? "/" + action : ""),
      requested ? { tag: requested } : undefined,
    );
    if (disposed) return;
    const previous = status.value.job;
    status.value = next;
    if (!remote.value.some((x) => x.tag === remoteTag.value))
      remoteTag.value = remote.value[0]?.tag || "";
    if (next.job) {
      timer = window.setTimeout(() => void refresh(), 1200);
    } else if (next.local.length) {
      const downloaded = next.local.find((x) => x.tag === (requested || previous));
      const version = props.manage
        ? downloaded?.tag || tag.value || next.selected || next.local[0]!.tag
        : next.selected;
      if (!version) return;
      const intent = upgrade;
      upgrade = undefined;
      const activate =
        clean.value && intent?.tag === downloaded?.tag && intent?.version === props.state.version;
      if (version !== tag.value) await load(version);
      if (
        activate &&
        !disposed &&
        !error.value &&
        !next.error &&
        !absent.value.length &&
        restarting.value &&
        tag.value === intent?.tag &&
        !Object.keys(changes.value).length &&
        !props.state.runtime.pending &&
        props.state.version === intent.version &&
        props.state.runtime.activeVersion === intent.version
      )
        save();
    }
  } catch {
    upgrade = undefined;
    error.value = "loadError";
  }
}
onMounted(async () => {
  void refresh();
  if (props.manage) {
    try {
      schedule.value = await callJson<Schedule>(props.client, "GET", "/geodata/auto");
    } catch {
      emit("error", t("loadError"));
    }
  }
});
onBeforeUnmount(() => {
  disposed = true;
  clearTimeout(timer);
});
function save() {
  void props.execute(async () => {
    const apply = restarting.value;
    const state = await callJson<LadderState>(props.client, "PUT", "/policy", {
      version: props.state.version,
      policy: policy.value,
      geoTag: tag.value,
    }).catch((reason: unknown) => {
      if (
        reason &&
        typeof reason === "object" &&
        "code" in reason &&
        (reason.code === "geo_invalid" || reason.code === "geo_missing")
      ) {
        throw new Error(t(reason.code), { cause: reason });
      }
      throw reason;
    });
    changes.value = {};
    status.value = { ...status.value, selected: tag.value };
    emit("saved", state);
    if (apply) await props.restart();
  });
}
function preset() {
  const auto =
    props.state.policy.groups.find((g) => g.name.toLowerCase() === "auto")?.name ||
    props.state.policy.groups[0]?.name ||
    props.state.nodes.find((n) => n.available)?.id;
  const defaults: Record<string, string> = {
    "GEOSITE,category-ads-all": "REJECT",
    "GEOSITE,cn": "DIRECT",
    "GEOIP,cn": "DIRECT",
  };
  if (auto) defaults["GEOSITE,gfw"] = auto;
  for (const [id, value] of Object.entries(defaults)) {
    if (counts.value[id]) changes.value[id] = value;
  }
  query.value = "";
  scope.value = "configured";
}
</script>

<template>
  <div class="geo" :class="{ management: manage }">
    <div v-if="manage" class="versions">
      <div class="row version">
        <Database :size="18" /><strong>GeoIP + GeoSite</strong>
        <select
          v-if="status.local.length"
          :aria-label="t('local')"
          :value="tag"
          :disabled="loading || busy"
          @change="load(($event.target as HTMLSelectElement).value)"
        >
          <option v-for="r in status.local" :key="r.tag" :value="r.tag">
            {{ r.tag }}{{ r.tag === status.selected ? " · " + t("draft") : "" }}
          </option>
        </select>
        <button class="button push" :disabled="!!status.job || loading" @click="refresh('check')">
          <RefreshCw :size="14" />{{ status.job === "check" ? t("checking") : t("check") }}
        </button>
        <select
          v-if="remote.length"
          v-model="remoteTag"
          :aria-label="t('remote')"
          :disabled="!!status.job"
        >
          <option v-for="r in remote" :key="r.tag" :value="r.tag">{{ r.tag }}</option>
        </select>
        <button
          v-if="remote.length"
          class="button"
          :disabled="!!status.job || loading || busy || !!state.runtime.pending"
          :title="clean ? t('caution') : t('retention')"
          @click="download"
        >
          <Download :size="14" />{{
            status.job && status.job !== "check"
              ? t("downloading")
              : clean
                ? t("upgrade")
                : t("download")
          }}
        </button>
      </div>
      <small
        >GitHub · Loyalsoldier/v2ray-rules-dat · {{ number.format(status.local.length) }}
        {{ t(status.local.length === 1 ? "oneVersion" : "versions")
        }}{{ tag ? " · " + t("verified") : ""
        }}{{ status.remote.length && !remote.length ? " · " + t("latest") : "" }}</small
      >
      <div v-if="schedule" class="auto-update">
        <label class="check"
          ><input
            type="checkbox"
            :disabled="busy || !schedule.installed"
            :checked="schedule.enabled"
            @change="toggle"
          />{{ t("automatic") }}</label
        >
        <small>{{ t(schedule.installed ? "daily" : "unavailable") }}</small>
        <small v-if="schedule.last && schedule.result"
          >{{ t("last") }} ·
          {{ formatDesktopDateTime(schedule.last, { includeZoneLabel: false }) }} ·
          {{ t(schedule.result === "current" ? "latest" : schedule.result) }}</small
        >
      </div>
    </div>
    <template v-if="tag && !manage">
      <div class="row filters">
        <div class="tabs">
          <button
            v-for="(items, k) in groups"
            :key="k"
            :class="{ chosen: !query && scope === k }"
            @click="
              query = '';
              scope = k;
            "
          >
            {{ t(k) }} {{ number.format(items.length) }}
          </button>
        </div>
        <div class="search push">
          <Search :size="15" /><input
            v-model="query"
            type="search"
            :aria-label="t('search')"
            :placeholder="t('placeholder')"
          />
        </div>
      </div>
      <div ref="list" class="geo-list">
        <div v-for="id in rows" :key="id" class="geo-item">
          <div class="name">
            <strong>{{ title(id) }}</strong
            ><small>{{ id.replace(",", " · ") }}</small>
          </div>
          <small>{{
            counts[id] === undefined
              ? t("missing")
              : number.format(counts[id]) + " " + t(counts[id] === 1 ? "oneEntry" : "entries")
          }}</small>
          <select
            :aria-label="t('exit').replace('{name}', title(id))"
            :value="refs.get(id) || ''"
            :disabled="busy || loading"
            @change="changes[id] = ($event.target as HTMLSelectElement).value"
          >
            <option value="">{{ t("disabled") }}</option>
            <option v-for="exit in exitChoices" :key="exit.value" :value="exit.value">
              {{ exit.label }}
            </option>
          </select>
        </div>
        <small v-if="!rows.length" class="empty">{{ query ? t("noMatches") : t("empty") }}</small>
      </div>
      <div v-if="pages > 1" class="row pager">
        <small>{{ number.format(filtered.length) }} {{ t("items") }}</small
        ><button class="text-action push" :disabled="!page" @click="page--">
          {{ t("previous") }}</button
        >{{ number.format(page + 1) }} / {{ number.format(pages)
        }}<button class="text-action" :disabled="page + 1 === pages" @click="page++">
          {{ t("next") }}
        </button>
      </div>
    </template>
    <div v-if="tag && (!manage || changed)" class="row foot">
      <small v-if="absent.length" class="geo-missing-note">{{
        t("absent").replace(
          "{names}",
          absent.slice(0, 3).join(desktopLocale === "zh-CN" ? "、" : ", "),
        )
      }}</small>
      <small v-else>{{ restarting ? t("caution") : changed ? t("pending") : t("order") }}</small>
      <button v-if="!manage" class="button push" :disabled="busy || loading" @click="preset">
        {{ t("preset") }}
      </button>
      <button
        class="button primary"
        :class="{ push: manage }"
        :disabled="
          busy || loading || !changed || !!absent.length || !!state.runtime.pending || !!status.job
        "
        @click="save"
      >
        {{ t(restarting ? "restart" : "save") }}
      </button>
    </div>
    <div v-else-if="!manage && !tag" class="empty">
      <strong>{{ loading ? t("loading") : t("start") }}</strong>
      <p>{{ t("instructions") }}</p>
      <button v-if="!loading" class="button" @click="emit('settings')">{{ t("settings") }}</button>
    </div>
  </div>
</template>
<style scoped>
.geo {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
  overflow: auto;
  container-type: inline-size;
}
.geo.management {
  flex: none;
  overflow: visible;
  border: 1px solid var(--border);
  border-radius: 6px;
}
.management .versions,
.management .foot {
  background: var(--surface-muted);
  border: 0;
  border-radius: 6px;
}
.auto-update {
  margin-top: 12px;
  padding-top: 12px;
  border-top: 1px solid var(--border);
  display: grid;
  gap: 6px;
}
.versions,
.foot,
.filters,
.pager {
  padding: 10px 16px;
  flex-wrap: wrap;
}
.version {
  flex-wrap: wrap;
  gap: 8px;
  margin-bottom: 6px;
}
.versions,
.filters,
.geo-item {
  border-bottom: 1px solid var(--border);
}
.versions,
.foot {
  background: var(--surface-subtle);
}
.filters .tabs {
  flex-wrap: wrap;
}
.filters .tabs button {
  padding: 5px 9px;
}
.filters .search {
  min-width: 160px;
}
.geo-list {
  overflow: auto;
  flex: 1;
  min-height: 108px;
}
.geo-item {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto minmax(132px, 25%);
  align-items: center;
  gap: 18px;
  padding: 8px 16px;
}
.geo-item:hover {
  background: var(--surface-subtle);
}
.geo-item select {
  width: 100%;
  max-width: none;
}
.name {
  overflow-wrap: anywhere;
}
.name small {
  font-family: monospace;
}
.empty {
  margin: auto;
  text-align: center;
  padding: 24px;
  color: var(--text-muted);
}
.foot small {
  white-space: normal;
  flex: 1;
  min-width: 110px;
}
.geo-missing-note {
  color: var(--danger);
}
.pager {
  font-size: 12px;
}
@container (max-width:620px) {
  .geo-item {
    gap: 8px;
  }
  .filters,
  .foot,
  .versions {
    padding: 7px 10px;
  }
  .version,
  .filters {
    gap: 5px;
  }
  .filters .tabs button {
    padding: 4px 6px;
  }
}
</style>
