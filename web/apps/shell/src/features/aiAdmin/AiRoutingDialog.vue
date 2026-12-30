<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import type { AppManifest } from "@desktop/core";
import { createFallbackUuid } from "@desktop/core/id";
import FormModal from "@desktop/ui/FormModal.vue";
import type { RoutingView } from "../desktop/useDesktop";
import { ApiError, request } from "../auth/api";
import { useDesktopFeedbackStore } from "../feedback/store";
import { useSudoStore } from "../sudo/store";
import { scopeKey } from "./budgets";

interface Policy {
  appId: string;
  accountId: string;
  capability: string;
  purpose: string;
  channels: string[];
  priority: string;
  allowRemote: boolean;
  maximumUsd: number;
  enabled: boolean;
  revision: number;
  allowTasks: boolean;
}
interface Channel {
  key: string;
  capability: string;
  priceUsd: number;
  unit: string;
}
interface Snapshot {
  policies: Policy[];
  channels: Channel[];
  accountId: string;
}
interface Receipt {
  status: string;
  ids: string[];
  invocationId?: string;
  model?: string;
  version?: string;
  location?: string;
  durationMs: number;
  policyVersion: number;
  reason?: string;
  costUsd?: number;
}
interface Usage {
  requestId: string;
  taskScope?: string;
  id: string;
  app: string;
  account: string;
  purpose: string;
  capability: string;
  model: string;
  version: string;
  location: string;
  revision: number;
  attempt: number;
  reason?: string;
  status: string;
  error?: string;
  cost: string;
  durationMs: number;
  unit: string;
  units: number;
  createdAtMs: number;
}
const props = defineProps<{ apps: readonly AppManifest[]; locale?: string; view: RoutingView }>();
const emit = defineEmits<{ close: [] }>();
const t = (zh: string, en: string) => (props.locale === "en-US" ? en : zh);
// 桌面 SDK 1.2.3 的 FormModal 尚未开放关闭与取消文案, 只补齐当前对话框。
function localizeActions(dialog: HTMLDialogElement) {
  const cancel = dialog.querySelector<HTMLButtonElement>(".modal-footer > button.secondary");
  const close = dialog.querySelector<HTMLButtonElement>(".window-chrome-close");
  if (cancel) cancel.textContent = t("取消", "Cancel");
  close?.setAttribute("aria-label", t("关闭", "Close"));
}
const vActionLabels = { mounted: localizeActions, updated: localizeActions };
function describe(code?: string) {
  const labels: Record<string, string> = {
    policy: t("无可用策略", "No active policy"),
    local_only: t("禁止外发", "Local only"),
    unavailable: t("渠道不可用", "Unavailable"),
    pressure: t("本机忙", "Host busy"),
    paid_fallback: t("需明确指定收费备用渠道", "Name the paid fallback explicitly"),
    price_limit: t("超过单次上限", "Above price limit"),
    deadline: t("时限不足", "Deadline too short"),
    order: t("配置顺序", "Configured order"),
    quality: t("质量优先", "Quality first"),
    speed: t("速度优先", "Speed first"),
    cost: t("费用优先", "Cost first"),
    preview: t("预览，费用为预占上限", "Preview, maximum reservation"),
    abstained: t("拒判", "Abstained"),
    ai_abstained: t("拒判", "Abstained"),
    ai_revoked: t("撤权后丢弃", "Discarded after revocation"),
    ai_expired: t("过期丢弃", "Expired"),
    unconfirmed: t("待对账，请勿重试", "Reconcile before retrying"),
    ai_budget_required: t("请先设置限额", "Set a budget first"),
    ai_budget_exceeded: t("额度不足", "Insufficient budget"),
    success: t("成功", "Success"),
    no_route: t("无匹配渠道", "No matching channel"),
  };
  if (!code) return "";
  return labels[code] ? labels[code] + " (" + code + ")" : code;
}
const settings = props.view === "settings";
const trial = props.view === "playground";
const title = computed(() =>
  settings
    ? t("能力路由", "Capability routing")
    : trial
      ? t("路由试验", "Test routing")
      : t("路由记录", "Routing records"),
);
const sudo = useSudoStore();
const feedback = useDesktopFeedbackStore();
const controller = new AbortController();
const signal = controller.signal;
const path = "/api/system/ai/routing";
const busy = ref(false);
const error = ref("");
const snapshot = ref<Snapshot>({ policies: [], channels: [], accountId: "" });
const usage = ref<Usage[]>([]);
const filter = ref("");
const receipt = ref<Receipt>();
const selected = ref(-1);
const example = ref(0);
const samples = ["这次用英文", "仅本轮", "项目偏好", "待确认"];
const candidates = ["once", "project", "confirm"].map((id, i) => ({ id, label: samples[i + 1]! }));
function defaults(): Policy {
  return {
    appId: "ai-playground",
    accountId: snapshot.value.accountId,
    capability: "decision",
    purpose: "playground",
    channels: [],
    priority: "order",
    allowRemote: false,
    maximumUsd: 0,
    enabled: true,
    revision: 0,
    allowTasks: false,
  };
}
const draft = ref(defaults());
const apps = computed(() => [
  ...new Set(["ai-playground", "harbor-mind", ...props.apps.map((a) => a.id), draft.value.appId]),
]);
const channels = computed(() =>
  snapshot.value.channels.filter((c) => c.capability === draft.value.capability),
);
const valid = computed(() => {
  const p = draft.value;
  return (
    typeof p.maximumUsd === "number" &&
    p.maximumUsd >= 0 &&
    p.maximumUsd <= 1000 &&
    (!settings ||
      (!!scopeKey("account", "", p.accountId) &&
        /^[a-zA-Z0-9._-]{1,80}$/.test(p.purpose) &&
        p.channels.length > 0 &&
        new Set(p.channels).size === p.channels.length &&
        (!p.enabled || p.channels.every((key) => channels.value.some((c) => c.key === key)))))
  );
});
function resetChannels() {
  draft.value.channels = channels.value.slice(0, 1).map((c) => c.key);
}
function choose() {
  const p = snapshot.value.policies[selected.value];
  draft.value = p ? { ...p, channels: p.channels.slice() } : defaults();
  if (!p) resetChannels();
}
watch(
  [draft, example],
  () => {
    receipt.value = undefined;
  },
  { deep: true },
);
async function load() {
  busy.value = true;
  error.value = "";
  try {
    if (settings) {
      snapshot.value = await request<Snapshot>(path, { signal });
      selected.value = -1;
      choose();
    } else if (!trial)
      usage.value = await request<Usage[]>(path + "/usage?capability=" + filter.value, { signal });
  } catch {
    error.value = t(
      "无法读取路由，请检查内核版本与管理员权限。",
      "Check kernel version and administrator access.",
    );
  } finally {
    busy.value = false;
  }
}
async function submit(preview = false) {
  if (busy.value || error.value || !valid.value) return;
  if (!settings && !trial) {
    await load();
    return;
  }
  busy.value = true;
  const p = draft.value;
  try {
    if (!preview && (settings || p.allowRemote || p.maximumUsd > 0) && !sudo.isElevated) {
      try {
        await sudo.requestElevation({
          appName: title.value,
          reason: p.appId + " · " + p.capability + " · " + p.maximumUsd + " USD",
          signal,
        });
      } catch {
        return;
      }
    }
    if (settings) {
      await request<Policy>(path, { method: "PUT", signal, body: JSON.stringify(p) });
      emit("close");
      void feedback.tip({ type: "success", content: t("路由策略已保存", "Routing policy saved") });
    } else {
      receipt.value = undefined;
      receipt.value = await request<Receipt>(path + (preview ? "/test?preview=1" : "/test"), {
        method: "POST",
        signal,
        body: JSON.stringify({
          requestId: createFallbackUuid(),
          purpose: "playground",
          capability: p.capability,
          query: samples[example.value],
          candidates,
          limit: p.capability === "decision" ? 1 : 3,
          localOnly: !p.allowRemote,
          maximumUsd: p.maximumUsd,
          timeoutMs: 2000,
        }),
      });
    }
  } catch (e) {
    if (e instanceof ApiError && e.status === 409)
      error.value = t("策略已更改，请重新加载并确认。", "Policy changed. Reload and review.");
    else if (!signal.aborted)
      void feedback.tip({
        type: "error",
        content: settings
          ? t("保存失败，请检查配置与权限。", "Check configuration and access.")
          : t(
              "未收到回执，请先核对路由记录。",
              "No receipt. Check routing records before retrying.",
            ),
      });
  } finally {
    busy.value = false;
  }
}
onMounted(load);
onBeforeUnmount(() => controller.abort());
</script>
<template>
  <FormModal
    v-action-labels
    :busy-text="t('处理中…', 'Working…')"
    :open="true"
    :title="title"
    :busy="busy"
    :show-reset="false"
    :maximizable="false"
    :confirm-disabled="!!error || !valid"
    :confirm-text="
      settings ? t('保存', 'Save') : trial ? t('运行样例', 'Run sample') : t('刷新', 'Refresh')
    "
    @cancel="emit('close')"
    @confirm="submit()"
  >
    <div v-if="error" role="alert">
      {{ error }}
      <button type="button" class="button secondary" @click="load">
        {{ t("重新加载", "Reload") }}
      </button>
    </div>
    <fieldset v-else-if="settings || trial" :disabled="busy">
      <template v-if="settings">
        <label v-if="snapshot.policies.length" class="wide"
          >{{ t("策略", "Policy") }}
          <select v-model="selected" @change="choose">
            <option :value="-1">{{ t("新增策略", "New policy") }}</option>
            <option v-for="(p, i) in snapshot.policies" :key="i" :value="i">
              {{ p.appId }} · {{ p.accountId }} · {{ p.capability }} / {{ p.purpose }} · v{{
                p.revision
              }}
              {{ p.enabled ? "" : t("停用", "Off") }}
            </option>
          </select></label
        >
        <label
          >{{ t("应用", "Application")
          }}<select
            v-model="draft.appId"
            :disabled="!!draft.revision"
            @change="
              draft.purpose =
                draft.appId === 'harbor-mind'
                  ? 'card-order'
                  : draft.appId === 'ai-playground'
                    ? 'playground'
                    : ''
            "
          >
            <option v-for="id in apps" :key="id">{{ id }}</option>
          </select></label
        >
        <label
          >{{ t("账号 ID", "Account ID")
          }}<input v-model.trim="draft.accountId" inputmode="numeric" :disabled="!!draft.revision"
        /></label>
        <label
          >{{ t("用途", "Purpose")
          }}<input v-model.trim="draft.purpose" maxlength="80" :disabled="!!draft.revision"
        /></label>
      </template>
      <label
        >{{ t("能力", "Capability")
        }}<select v-model="draft.capability" :disabled="!!draft.revision" @change="resetChannels">
          <option value="decision">Decision</option>
          <option value="rerank">Rerank</option>
        </select></label
      >
      <template v-if="settings">
        <label v-for="(key, i) in draft.channels" :key="i" class="wide"
          >{{ i ? t("备用渠道", "Fallback") + " " + i : t("首选渠道", "Primary channel") }}
          <select
            :value="key"
            @change="
              ($event.target as HTMLSelectElement).value
                ? (draft.channels[i] = ($event.target as HTMLSelectElement).value)
                : draft.channels.splice(i, 1)
            "
          >
            <option v-if="i" value="">{{ t("移除", "Remove") }}</option>
            <option v-if="!channels.some((c) => c.key === key)" :value="key" disabled>
              {{ key }} · {{ t("不可用", "Unavailable") }}
            </option>
            <option
              v-for="c in channels"
              :key="c.key"
              :value="c.key"
              :disabled="c.key !== key && draft.channels.includes(c.key)"
            >
              {{ c.key }} · {{ c.priceUsd }} USD / {{ c.unit }}
            </option>
          </select></label
        >
        <button
          v-if="draft.channels.length < 3 && channels.some((c) => !draft.channels.includes(c.key))"
          type="button"
          class="button secondary"
          @click="draft.channels.push(channels.find((c) => !draft.channels.includes(c.key))!.key)"
        >
          {{ t("添加备用渠道", "Add fallback") }}
        </button>
        <label
          >{{ t("优先依据", "Priority")
          }}<select v-model="draft.priority">
            <option value="order">{{ t("配置顺序", "Order") }}</option>
            <option value="cost">{{ t("最低费用", "Cost") }}</option>
            <option value="speed">{{ t("最快响应", "Speed") }}</option>
            <option value="quality">{{ t("最高质量", "Quality") }}</option>
          </select></label
        >
      </template>
      <label v-else
        >{{ t("合成样例", "Synthetic sample")
        }}<select v-model="example">
          <option v-for="(s, i) in samples" :key="s" :value="i">{{ s }}</option>
        </select></label
      >
      <label
        >{{ t("单次上限 (USD)", "Per call (USD)")
        }}<input v-model.number="draft.maximumUsd" type="number" min="0" max="1000" step="any"
      /></label>
      <label class="check"
        ><input v-model="draft.allowRemote" type="checkbox" />{{
          t("允许线上渠道", "Allow online")
        }}</label
      >
      <template v-if="settings">
        <label class="check"
          ><input v-model="draft.allowTasks" type="checkbox" />{{
            t("允许委托任务", "Allow delegated tasks")
          }}</label
        >
        <label class="check"
          ><input v-model="draft.enabled" type="checkbox" />{{
            t("启用策略", "Enable policy")
          }}</label
        >
        <small class="wide">{{
          t(
            "local.exact 仅匹配相同标签。未命中时交由调用方确认，收费调用还需通过限额检查。",
            "local.exact matches identical labels only. The caller reviews misses. Paid calls require a budget.",
          )
        }}</small>
      </template>
      <template v-else>
        <small class="wide">{{
          t(
            "仅用 ai-playground 的 playground 策略。预览不派发，运行样例可能计费。",
            "Uses ai-playground / playground. Preview sends nothing. Running can incur charges.",
          )
        }}</small>
        <button type="button" class="button secondary" :disabled="!valid" @click="submit(true)">
          {{ t("预览选路", "Preview route") }}
        </button>
        <output v-if="receipt" class="wide"
          >{{ describe(receipt.status) }} {{ describe(receipt.reason) }}
          {{ receipt.ids.join(", ") }} <br />{{ receipt.location }} {{ receipt.model }}
          {{ receipt.version }} · v{{ receipt.policyVersion }} · {{ receipt.durationMs }} ms ·
          {{ receipt.costUsd ?? "—" }} USD {{ receipt.invocationId }}</output
        >
      </template>
    </fieldset>
    <section v-else>
      <label
        >{{ t("能力", "Capability")
        }}<select v-model="filter" :disabled="busy" @change="load">
          <option value="">{{ t("全部", "All") }}</option>
          <option value="decision">Decision</option>
          <option value="rerank">Rerank</option>
        </select></label
      >
      <p v-if="!usage.length">{{ t("暂无路由记录", "No routing records") }}</p>
      <article v-for="row in usage" :key="row.id">
        <strong
          >{{ row.capability }} · {{ row.model }} {{ row.version }} / {{ row.location }}</strong
        >
        <div>
          {{ describe(row.status) }} {{ describe(row.error) }} · {{ row.durationMs }} ms ·
          {{ row.units }} × {{ row.unit }} ·
          {{ ["reserved", "unconfirmed"].includes(row.status) ? t("预占", "Reserved") : "" }}
          {{ row.cost }} USD
        </div>
        <small
          >{{ row.app }} · {{ row.account }} / {{ row.purpose }} · v{{ row.revision }} #{{
            row.attempt
          }}
          {{ describe(row.reason) }} {{ row.taskScope }}<br />{{
            new Date(row.createdAtMs).toLocaleString(locale)
          }}
          · {{ row.id }}<br />{{ t("请求", "Request") }} {{ row.requestId }}</small
        >
      </article>
    </section>
  </FormModal>
</template>
<style scoped>
fieldset,
section {
  max-height: min(56vh, 520px);
  overflow: auto;
  min-width: 0;
  padding: 4px;
  border: 0;
  margin: 0;
  overflow-wrap: anywhere;
}
fieldset {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 353px), 1fr));
  gap: 14px 16px;
}
label {
  display: grid;
  gap: 6px;
  min-width: 0;
}
.check {
  display: flex;
  align-items: center;
}
.wide {
  grid-column: 1/-1;
}
select,
input:not([type="checkbox"]) {
  min-width: 0;
  width: 100%;
  padding: 6px 10px;
  min-height: 34px;
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  color: var(--text);
  font: inherit;
}
option {
  background: var(--surface);
  color: var(--text);
}
article,
output {
  padding: 10px 0;
  border-top: 1px solid var(--border-strong);
  line-height: 1.6;
}
small {
  color: var(--text-muted);
  line-height: 1.55;
}
@media (max-width: 420px) {
  fieldset {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
