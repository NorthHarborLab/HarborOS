<script setup lang="ts">
import { ref, computed, toRaw } from "vue";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import type { LadderState, LadderGroup, LadderRule, LadderAppBinding } from "@harbor/desktop-sdk";
import type { Editor, Choice } from "../definitions/types";
import { fields, modes } from "../definitions/constants";
import { preset, presets } from "../policy";
import { parseQr } from "../qr";
const props = defineProps<{
  kind: Editor;
  index: number;
  path: string;
  app: string;
  state: LadderState;
  choices: Choice[];
  lines: string[];
  error: string;
  busy: boolean;
  target: string;
}>();
const emit = defineEmits<{ close: []; submit: [draft: ReturnType<typeof start>] }>();
function start() {
  const policy = structuredClone(props.state.policy);
  const binding: LadderAppBinding = {
    ...(policy.bindings.find((b) => b.path === props.path) ?? {
      name: props.app,
      path: props.path,
      outbound: policy.settings.outbound,
    }),
  };
  const group: LadderGroup = policy.groups[props.index] ?? {
    name: "",
    mode: "url-test",
    members: [],
  };
  const rule: LadderRule = policy.rules[props.index] ?? {
    name: "",
    enabled: true,
    matchAll: true,
    conditions: [{ kind: "DOMAIN-SUFFIX", value: "", negate: false }],
    outbound: "DIRECT",
  };
  const set = policy.sets?.[props.index];
  const dns = policy.dnsPolicy ?? {
    servers: [policy.settings.resolver],
    bootstrap: [policy.settings.resolver],
    rules: [],
  };
  const selector = dns.rules[props.index] ?? {
    kind: "DOMAIN-SUFFIX",
    value: "",
    outbound: "DIRECT",
    servers: dns.servers,
  };
  return {
    set: {
      name: set?.name ?? "",
      id: set?.id ?? "",
      remote: set?.remote ?? false,
      kind: set?.kind ?? "domain",
      interval: set?.interval ?? 0,
      data: set?.remote ? "" : (set?.entries.join("\n") ?? ""),
    },
    dns,
    selector,
    upstream: dns.servers.join("\n"),
    bootstrap: dns.bootstrap.join("\n"),
    ruleServers: selector.servers.join("\n"),
    mode: "智能分流",
    proxy: props.choices[2]?.value ?? "",
    collection: policy.sets?.[0]?.id ?? "",
    policy,
    binding,
    group,
    rule,
    name: "",
    data: "",
    interval: 24,
    exclusions: policy.settings.exclusions.join("\n"),
  };
}
function submitDraft() {
  const data = structuredClone(toRaw(draft.value));
  const split = (v: string) => v.split(/\s+/).filter(Boolean);
  if (props.kind === "选择预设")
    data.policy = preset(data.policy, data.mode, data.proxy, data.collection);
  if (props.kind === "配置 DNS") {
    data.dns.servers = split(data.upstream);
    data.dns.bootstrap = split(data.bootstrap);
    data.policy.settings.resolver = data.dns.bootstrap[0] ?? "";
    data.policy.dnsPolicy = data.dns;
  }
  if (props.kind === "解析规则") {
    data.selector.servers = split(data.ruleServers);
    data.dns.rules[props.index] = data.selector;
    data.policy.dnsPolicy = data.dns;
  }
  emit("submit", data);
}
const draft = ref(start()),
  qrError = ref("");
const confirm = computed(() => ["移除", "暂停代理", "断开连接", "发布配置"].includes(props.kind));
const prompt = computed(() =>
  props.kind === "暂停代理"
    ? "停止代理后系统将恢复原有网络，现有代理连接会中断。"
    : props.kind === "断开连接"
      ? "断开后应用可能会自动重连。"
      : "移除后请重新发布配置。已被策略引用的项目需先解除绑定。",
);
async function scan(event: Event) {
  const file = (event.target as HTMLInputElement).files?.[0];
  if (!file) return;
  try {
    draft.value.data = await parseQr(file);
    qrError.value = "";
  } catch {
    qrError.value = "未识别到分享二维码";
  }
}
async function readSet(event: Event) {
  const file = (event.target as HTMLInputElement).files?.[0];
  if (!file) return;
  if (file.size > 1048576) {
    qrError.value = "文件不能超过 1 MiB";
    return;
  }
  draft.value.set.data = await file.text();
  qrError.value = "";
}
function chooseApp() {
  const app = props.state.runtime.apps.find((a) => a.path === draft.value.binding.path);
  draft.value.binding.name = app?.name ?? draft.value.binding.path.split("/").pop() ?? "";
}
</script>
<template>
  <FormModal
    open
    :maximizable="false"
    :busy="busy"
    :title="kind"
    :confirm-text="confirm ? kind : '保存'"
    :show-reset="!confirm"
    @reset="draft = start()"
    @cancel="emit('close')"
    @confirm="submitDraft"
  >
    <div class="editor">
      <template v-if="kind === '添加应用' || kind === '更改出口'">
        <label
          >可执行文件路径或进程名称<input
            v-model.trim="draft.binding.path"
            list="discovered-apps"
            :disabled="kind === '更改出口'"
            placeholder="/usr/bin/firefox"
            @change="chooseApp"
        /></label>
        <datalist id="discovered-apps">
          <option v-for="item in state.runtime.apps" :key="item.path" :value="item.path">
            {{ item.name }}
          </option>
        </datalist>
        <label>应用名称<input v-model.trim="draft.binding.name" maxlength="80" /></label>
        <label
          >出站策略<select v-model="draft.binding.outbound">
            <option value="">跟随默认策略（移除绑定）</option>
            <option v-for="opt in choices" :key="opt.value" :value="opt.value">
              {{ opt.label }}
            </option>
          </select></label
        >
        <label class="check"
          ><input type="checkbox" v-model="draft.binding.forced" />强制绑定，优先于目标规则</label
        >
        <small>请选择实际联网的可执行文件。启动脚本和共享运行时可能对应不同进程。</small>
      </template>
      <template v-else-if="kind === '导入节点' || kind === '添加订阅'">
        <label v-if="kind === '添加订阅'"
          >订阅名称<input v-model.trim="draft.name" maxlength="80"
        /></label>
        <label
          >{{
            kind === "添加订阅"
              ? "HTTPS 订阅地址"
              : "分享链接（含 VLESS + REALITY）、Base64 或 Clash 节点"
          }}<textarea v-model.trim="draft.data" autocomplete="off" spellcheck="false" rows="5" />
        </label>
        <label v-if="kind === '添加订阅'"
          >更新间隔（小时，0 为手动更新）<input
            v-model.number="draft.interval"
            type="number"
            min="0"
            max="720"
        /></label>
        <label
          >从二维码图片读取<input type="file" accept="image/png,image/jpeg" @change="scan" /></label
        ><small>{{ qrError }}</small>
      </template>
      <template v-else-if="kind === '代理组'">
        <label>代理组名称<input v-model.trim="draft.group.name" :disabled="index >= 0" /></label>
        <label
          >选择方式<select v-model="draft.group.mode">
            <option v-for="(name, id) in modes" :key="id" :value="id">{{ name }}</option>
          </select></label
        >
        <small>手动模式使用首个成员。取消选择再重新勾选可更改优先顺序。</small>
        <label v-for="node in state.nodes" :key="node.id" class="check"
          ><input v-model="draft.group.members" type="checkbox" :value="node.id" />{{ node.name }}
          {{
            draft.group.members.includes(node.id)
              ? " · " + (draft.group.members.indexOf(node.id) + 1)
              : ""
          }}</label
        >
      </template>
      <template v-else-if="kind === '编辑规则集'">
        <div class="desktop-form-grid">
          <label>名称<input v-model.trim="draft.set.name" maxlength="80" /></label>
          <label
            >条目类型<select v-model="draft.set.kind">
              <option value="domain">域名</option>
              <option value="ipcidr">IP / CIDR</option>
            </select></label
          >
          <label
            >来源<select v-model="draft.set.remote" @change="draft.set.data = ''">
              <option :value="false">本地文本 / 文件</option>
              <option :value="true">HTTPS 订阅</option>
            </select></label
          >
          <label v-if="draft.set.remote"
            >更新间隔（小时，0 为手动）<input
              v-model.number="draft.set.interval"
              type="number"
              min="0"
              max="720"
          /></label>
          <label v-else
            >导入 TXT 或 YAML<input type="file" accept=".txt,.yaml,.yml" @change="readSet"
          /></label>
        </div>
        <label v-if="draft.set.remote"
          >HTTPS 地址<input
            v-model.trim="draft.set.data"
            type="password"
            autocomplete="off"
            placeholder="更新已有订阅时留空保留原地址"
        /></label>
        <label v-else
          >每行一项，域名后缀使用 +.example.org<textarea
            v-model="draft.set.data"
            rows="8"
            spellcheck="false"
          />
        </label>
        <small v-if="qrError" role="alert">{{ qrError }}</small>
        <small>支持纯文本或 YAML payload。保存后仅更新草稿。</small>
      </template>
      <template v-else-if="kind === '配置 DNS'">
        <label class="check"
          ><input type="checkbox" v-model="draft.policy.settings.dns" />启用内置解析</label
        >
        <label
          >解析模式<select v-model="draft.policy.settings.fakeIp">
            <option :value="false">真实 IP</option>
            <option :value="true">Fake-IP</option>
          </select></label
        >
        <label
          >默认上游，每行一个<textarea
            v-model="draft.upstream"
            rows="4"
            placeholder="https://dns.example.org/dns-query"
          />
        </label>
        <small>支持 IP、udp://、tcp://、tls:// 和 https:// 地址。</small>
        <label>引导及代理节点解析，仅 IP<textarea v-model="draft.bootstrap" rows="3" /></label>
      </template>
      <template v-else-if="kind === '解析规则'">
        <label
          >匹配方式<select v-model="draft.selector.kind" @change="draft.selector.value = ''">
            <option value="DOMAIN">完整域名</option>
            <option value="DOMAIN-SUFFIX">域名后缀</option>
            <option value="RULE-SET">域名集合</option>
          </select></label
        >
        <label
          >匹配目标<select v-if="draft.selector.kind === 'RULE-SET'" v-model="draft.selector.value">
            <option
              v-for="set in state.policy.sets?.filter((x) => x.kind === 'domain')"
              :key="set.id"
              :value="set.id"
            >
              {{ set.name }}
            </option></select
          ><input v-else v-model.trim="draft.selector.value" placeholder="example.org"
        /></label>
        <label>上游，每行一个<textarea v-model="draft.ruleServers" rows="3" /></label>
        <label
          >解析出口<select v-model="draft.selector.outbound">
            <option
              v-for="opt in choices.filter((c) => c.value !== 'REJECT')"
              :key="opt.value"
              :value="opt.value"
            >
              {{ opt.label }}
            </option>
          </select></label
        >
      </template>
      <template v-else-if="kind === '选择预设'">
        <label
          >基础预设<select v-model="draft.mode">
            <option v-for="m in presets" :key="m">{{ m }}</option>
          </select></label
        >
        <label v-if="!['全部直连', '严格白名单'].includes(draft.mode)"
          >代理出口<select v-model="draft.proxy">
            <option v-for="opt in choices.slice(2)" :key="opt.value" :value="opt.value">
              {{ opt.label }}
            </option>
          </select></label
        >
        <label v-if="draft.mode === '仅指定代理'"
          >指定范围<select v-model="draft.collection">
            <option v-for="set in state.policy.sets" :key="set.id" :value="set.id">
              {{ set.name }}
            </option>
          </select></label
        >
        <strong
          >默认出口 · {{ choices.find((c) => c.value === state.policy.settings.outbound)?.label }} →
          {{
            choices.find(
              (c) =>
                c.value ===
                preset(state.policy, draft.mode, draft.proxy, draft.collection).settings.outbound,
            )?.label ?? "请先添加代理"
          }}</strong
        >
        <small v-if="draft.mode === '智能分流'"
          >加入 GeoSite CN 和 GeoIP CN 直连，运行时需具备对应数据库。</small
        >
        <small
          >替换原预设生成的规则。已有
          {{ state.policy.rules.filter((r) => !r.id?.startsWith("preset:")).length }} 条自定义策略和
          {{ state.policy.bindings.length }} 条应用绑定继续优先。</small
        >
      </template>
      <template v-else-if="kind === '编辑策略'">
        <div class="desktop-form-grid rule-form">
          <label class="check"
            ><input
              type="checkbox"
              v-model="draft.rule.general"
            />通用规则，在普通绑定之后匹配（拒绝及进程条件除外）</label
          >
          <label>策略名称<input v-model.trim="draft.rule.name" /></label>
          <label
            >匹配方式<select v-model="draft.rule.matchAll">
              <option :value="true">全部条件</option>
              <option :value="false">任意条件</option>
            </select></label
          >
          <div class="row condition" v-for="(condition, i) in draft.rule.conditions" :key="i">
            <select v-model="condition.kind" aria-label="条件字段">
              <option v-for="(name, id) in fields" :key="id" :value="id">{{ name }}</option>
            </select>
            <select
              v-if="condition.kind === 'RULE-SET'"
              v-model="condition.value"
              aria-label="规则集"
            >
              <option value="">选择规则集</option>
              <option v-for="set in state.policy.sets" :key="set.id" :value="set.id">
                {{ set.name }}
              </option>
            </select>
            <input
              v-else
              v-model.trim="condition.value"
              :placeholder="condition.kind === 'DST-PORT' ? '443/8000-8100' : '匹配值'"
            />
            <label class="check"><input type="checkbox" v-model="condition.negate" />取反</label
            ><button
              class="text-action"
              :disabled="draft.rule.conditions.length === 1"
              @click="draft.rule.conditions.splice(i, 1)"
            >
              删除
            </button>
          </div>
          <button
            class="text-action"
            @click="draft.rule.conditions.push({ kind: 'DOMAIN', value: '', negate: false })"
          >
            添加条件
          </button>
          <label
            >出站策略<select v-model="draft.rule.outbound">
              <option v-for="opt in choices" :key="opt.value" :value="opt.value">
                {{ opt.label }}
              </option>
            </select></label
          >
        </div></template
      >
      <template v-else-if="kind === '网络设置'">
        <div class="desktop-form-grid">
          <label
            >HTTP / SOCKS5 混合端口<input
              v-model.number="draft.policy.settings.mixedPort"
              type="number"
              min="1024"
              max="65535"
          /></label>
          <small>上游与解析模式请在 DNS 管理中调整</small>
          <label class="check"
            ><input v-model="draft.policy.settings.tun" type="checkbox" />启用 TUN 模式</label
          >
          <label class="check"
            ><input v-model="draft.policy.settings.ipv6" type="checkbox" />IPv6</label
          >
          <label class="check"
            ><input type="checkbox" v-model="draft.policy.settings.desktopProxy" />同步 GNOME
            系统代理</label
          >
          <label
            >共享给可信局域网（留空关闭）<input
              v-model.trim="draft.policy.settings.lanCidr"
              placeholder="192.168.1.0/24"
          /></label>
          <small
            >系统代理需登录用户启用 Ladder 桌面服务。局域网共享仅允许 /24 至 /32
            私有网段，无密码验证。</small
          >
          <label
            >额外排除网段（每行一个 CIDR）<textarea v-model="draft.exclusions" rows="4" />
          </label></div
      ></template>
      <template v-else-if="kind === '发布配置'">
        <strong
          >{{ state.policy.settings.tun ? "启用 TUN 透明代理" : "使用代理端口" }} ·
          {{ state.policy.settings.mixedPort }}</strong
        >
        <p v-if="state.policy.settings.lanCidr">
          允许 {{ state.policy.settings.lanCidr }} 使用代理端口，无密码验证。
        </p>
        <p v-if="state.policy.settings.desktopProxy">同步至已启用 Ladder 桌面服务的 GNOME 会话。</p>
        <p>发布会重启内核并中断现有代理连接。30 秒内未确认将恢复上一次配置。</p>
        <pre>{{ lines.join("\n") }}</pre>
      </template>
      <template v-else
        ><strong>{{ target }}</strong>
        <p>{{ prompt }}</p></template
      >
      <p v-if="error" role="alert">{{ error }}</p>
    </div>
  </FormModal>
</template>
