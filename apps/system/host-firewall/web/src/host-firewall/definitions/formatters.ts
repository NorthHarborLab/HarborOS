import {
  parseAppIntent,
  type DesktopHostFirewallChain,
  type DesktopHostFirewallChainInput,
  type DesktopHostFirewallMutationInput,
  type DesktopHostFirewallPolicy,
  type DesktopHostFirewallProtocol,
  type DesktopHostFirewallRule,
  type DesktopHostFirewallRuleInput,
  type DesktopHostFirewallState,
  type DesktopHostFirewallTarget,
  type DesktopOpenParams,
  type DesktopPrefillFirewallPortIntent,
} from "@mistyberry/desktop-sdk";
import {
  DEFAULT_ROLLBACK_TIMEOUT_SECONDS,
  PRIMARY_CHAIN_TABS,
  SERVICE_PRESET_OPTIONS,
  TARGET_OPTIONS,
} from "./constants";
import type {
  FirewallChainDraft,
  FirewallDiffSummary,
  FirewallPolicyDiffItem,
  FirewallRuleDiffItem,
  FirewallRuleRow,
  RuleEditorFormModel,
  RuleEditorValidationErrors,
  RuleSourceMode,
  SemanticTone,
  ServicePresetKey,
} from "./types";

const IPV4_CIDR_PATTERN =
  /^(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?:\.(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)){3}(?:\/(?:3[0-2]|[12]?\d))?$/;
const IPV6_CIDR_PATTERN = /^[0-9a-fA-F:]+(?:\/(?:12[0-8]|1[01]\d|[1-9]?\d))?$/;
const INTERFACE_PATTERN = /^[A-Za-z0-9_.+-]{1,32}$/;
const PORT_SEGMENT_PATTERN = /^\d{1,5}(?::\d{1,5})?$/;
const CHAIN_NAME_PATTERN = /^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$/;
const CONNTRACK_TOKEN_PATTERN = /^[A-Z_]{1,32}$/;

let draftRuleCounter = 0;

export function nextDraftRuleId(chain: string): string {
  draftRuleCounter += 1;
  return `${chain}-draft-${draftRuleCounter}`;
}

export function isValidAddressOrCidr(raw: string): boolean {
  const trimmed = raw.trim();
  if (!trimmed || trimmed.length > 96 || /[\s\0\r\n]/.test(trimmed)) return false;
  if (IPV4_CIDR_PATTERN.test(trimmed)) return true;
  if (trimmed.includes(":") && IPV6_CIDR_PATTERN.test(trimmed)) return true;
  return false;
}

export function isValidPortExpression(raw: string): boolean {
  const trimmed = raw.trim();
  if (!trimmed || trimmed.length > 96 || /[\s\0\r\n]/.test(trimmed)) return false;
  const parts = trimmed.split(",");
  if (parts.length === 0 || parts.length > 15) return false;
  for (const part of parts) {
    if (!PORT_SEGMENT_PATTERN.test(part)) return false;
    const [startText, endText] = part.split(":");
    const start = Number(startText);
    if (!Number.isInteger(start) || start < 1 || start > 65535) return false;
    if (endText !== undefined) {
      const end = Number(endText);
      if (!Number.isInteger(end) || end < 1 || end > 65535 || end < start) return false;
    }
  }
  return true;
}

export function parseNegatedField(value: string | null | undefined): {
  negated: boolean;
  address: string;
} {
  const trimmed = (value ?? "").trim();
  if (!trimmed) return { negated: false, address: "" };
  if (trimmed.startsWith("!")) {
    return { negated: true, address: trimmed.slice(1).trim() };
  }
  return { negated: false, address: trimmed };
}

export function composeAddressByMode(mode: RuleSourceMode, address: string): string | null {
  if (mode === "any") return null;
  const clean = address.trim().replace(/^!\s*/, "");
  if (!clean) return null;
  return mode === "except" ? `! ${clean}` : clean;
}

function isWildcardAddress(address: string | null | undefined): boolean {
  const { negated, address: clean } = parseNegatedField(address);
  if (negated) return false;
  return !clean || clean === "0.0.0.0/0" || clean === "::/0" || clean.toLowerCase() === "anywhere";
}

function describeAddressPhrase(address: string | null | undefined, isSource: boolean): string {
  if (isWildcardAddress(address)) {
    return isSource ? "任意来源" : "任意目标";
  }
  const { negated, address: clean } = parseNegatedField(address);
  if (negated) {
    return isSource ? `除 ${clean} 以外的来源` : `除 ${clean} 以外的目标`;
  }
  return clean;
}

function quoteIfNeeded(text: string): string {
  const sanitized = text.replace(/["\\\r\n\0]/g, " ").trim();
  if (!sanitized) return '""';
  return /\s/.test(sanitized) ? `"${sanitized}"` : sanitized;
}

export function compilePreviewRawSpec(input: {
  chain: string;
  target: string;
  protocol?: string | null;
  source?: string | null;
  destination?: string | null;
  inInterface?: string | null;
  outInterface?: string | null;
  sourcePorts?: string | null;
  destinationPorts?: string | null;
  connectionStates?: readonly string[];
  comment?: string | null;
}): string {
  const chain = input.chain.trim().toUpperCase() || "INPUT";
  const target = input.target.trim().toUpperCase() || "ACCEPT";
  const tokens: string[] = ["-A", chain];

  const inIface = parseNegatedField(input.inInterface);
  if (inIface.address && chain !== "OUTPUT") {
    if (inIface.negated) tokens.push("!");
    tokens.push("-i", inIface.address);
  }

  const outIface = parseNegatedField(input.outInterface);
  if (outIface.address && chain !== "INPUT") {
    if (outIface.negated) tokens.push("!");
    tokens.push("-o", outIface.address);
  }

  if (!isWildcardAddress(input.source)) {
    const src = parseNegatedField(input.source);
    if (src.negated) tokens.push("!");
    tokens.push("-s", src.address);
  }

  if (!isWildcardAddress(input.destination)) {
    const dst = parseNegatedField(input.destination);
    if (dst.negated) tokens.push("!");
    tokens.push("-d", dst.address);
  }

  const srcPorts = (input.sourcePorts ?? "").trim();
  const dstPorts = (input.destinationPorts ?? "").trim();
  let proto = (input.protocol ?? "all").trim().toLowerCase();
  if ((srcPorts || dstPorts) && (proto === "all" || !proto)) {
    proto = "tcp";
  }
  if (proto && proto !== "all") {
    tokens.push("-p", proto);
  }

  if (srcPorts && (proto === "tcp" || proto === "udp")) {
    if (srcPorts.includes(",")) {
      tokens.push("-m", "multiport", "--sports", srcPorts);
    } else {
      tokens.push("--sport", srcPorts);
    }
  }

  if (dstPorts && (proto === "tcp" || proto === "udp")) {
    if (dstPorts.includes(",")) {
      tokens.push("-m", "multiport", "--dports", dstPorts);
    } else {
      tokens.push("--dport", dstPorts);
    }
  }

  const states = (input.connectionStates ?? [])
    .map((s) => s.trim().toUpperCase())
    .filter((s) => CONNTRACK_TOKEN_PATTERN.test(s));
  if (states.length > 0) {
    tokens.push("-m", "conntrack", "--ctstate", states.join(","));
  }

  const comment = (input.comment ?? "").replace(/[\r\n\0]/g, " ").trim();
  if (comment) {
    tokens.push("-m", "comment", "--comment", quoteIfNeeded(comment));
  }

  tokens.push("-j", target);
  return tokens.join(" ");
}

export function buildClientHumanSummary(input: {
  chain: string;
  target: string;
  protocol?: string | null;
  source?: string | null;
  destination?: string | null;
  inInterface?: string | null;
  outInterface?: string | null;
  sourcePorts?: string | null;
  destinationPorts?: string | null;
  connectionStates?: readonly string[];
  comment?: string | null;
}): string {
  const chain = (input.chain || "INPUT").trim().toUpperCase();
  const targetUpper = (input.target || "ACCEPT").trim().toUpperCase();
  const verb =
    targetUpper === "ACCEPT"
      ? "允许"
      : targetUpper === "DROP"
        ? "拦截"
        : targetUpper === "REJECT"
          ? "拒绝"
          : targetUpper === "RETURN"
            ? "放行回落:"
            : `跳转至 ${targetUpper}`;

  const states = (input.connectionStates ?? []).map((item) => item.trim().toUpperCase());
  const dstPorts = (input.destinationPorts ?? "").trim();
  const srcPorts = (input.sourcePorts ?? "").trim();
  const inIface = parseNegatedField(input.inInterface);
  const outIface = parseNegatedField(input.outInterface);
  const comment = (input.comment ?? "").trim();
  const withComment = (text: string) => (comment ? `${text} — ${comment}` : text);

  const hasEstRel = states.includes("ESTABLISHED") && states.includes("RELATED");
  const isPureStateRule =
    !dstPorts && !srcPorts && isWildcardAddress(input.source) && !inIface.address;

  if (hasEstRel && isPureStateRule && targetUpper === "ACCEPT") {
    return withComment("允许 已建立或关联的连接回包");
  }

  if (
    states.length === 1 &&
    states[0] === "INVALID" &&
    isPureStateRule &&
    (targetUpper === "DROP" || targetUpper === "REJECT")
  ) {
    return withComment(`${verb} 状态无效的异常数据包`);
  }

  if (
    inIface.address === "lo" &&
    !inIface.negated &&
    !dstPorts &&
    isWildcardAddress(input.source)
  ) {
    return withComment(`${verb} 本机回环接口 (lo) 全部通信`);
  }

  if (outIface.address === "lo" && !outIface.negated && !dstPorts) {
    return withComment(`${verb} 本机回环接口 (lo) 出站通信`);
  }

  const srcPhrase = describeAddressPhrase(input.source, true);
  const dstPhrase = describeAddressPhrase(input.destination, false);
  const rawProto = (input.protocol ?? "all").trim().toLowerCase();
  const protoUpper = !rawProto || rawProto === "all" ? null : rawProto.toUpperCase();

  const qualifiers: string[] = [];
  if (inIface.address) {
    qualifiers.push(
      inIface.negated ? `非 ${inIface.address} 网卡入站` : `经 ${inIface.address} 网卡入站`,
    );
  }
  if (outIface.address) {
    qualifiers.push(
      outIface.negated ? `非 ${outIface.address} 网卡出站` : `经 ${outIface.address} 网卡出站`,
    );
  }

  let core: string;
  if (rawProto === "icmp") {
    core = `${verb} ${srcPhrase} 发送 ICMP Ping 与控制报文`;
  } else if (dstPorts) {
    const protoLabel = protoUpper ?? "TCP";
    const subject =
      chain === "OUTPUT"
        ? `出站访问 ${dstPhrase} ${protoLabel} ${dstPorts} 端口`
        : chain === "DOCKER-USER"
          ? `${srcPhrase} 访问容器映射 ${protoLabel} ${dstPorts} 端口`
          : `${srcPhrase} 访问 ${protoLabel} ${dstPorts} 端口`;
    core = `${verb} ${subject}`;
  } else if (srcPorts) {
    const protoLabel = protoUpper ?? "TCP";
    core = `${verb} ${srcPhrase} 源端口 ${protoLabel} ${srcPorts} 的流量`;
  } else if (protoUpper) {
    core = `${verb} ${srcPhrase} 的全部 ${protoUpper} 协议流量`;
  } else if (chain === "OUTPUT" && !isWildcardAddress(input.destination)) {
    core = `${verb} 访问 ${dstPhrase} 的全部流量`;
  } else if (chain === "DOCKER-USER") {
    core = `${verb} ${srcPhrase} 访问容器映射端口流量`;
  } else {
    core = `${verb} ${srcPhrase} 的全部流量`;
  }

  if (!isWildcardAddress(input.destination) && chain !== "OUTPUT" && !core.includes(dstPhrase)) {
    qualifiers.push(`目标 ${dstPhrase}`);
  }
  if (states.length > 0 && !(hasEstRel && isPureStateRule)) {
    qualifiers.push(`状态 ${states.join(",")}`);
  }

  return withComment(qualifiers.length > 0 ? `${core} (${qualifiers.join(", ")})` : core);
}

export function classifyTargetMeta(target: string): {
  label: string;
  shortLabel: string;
  tone: SemanticTone;
} {
  const upper = (target || "").trim().toUpperCase();
  const match = TARGET_OPTIONS.find((item) => item.value === upper);
  if (match) {
    return { label: match.label, shortLabel: match.shortLabel, tone: match.tone };
  }
  if (upper === "RETURN") {
    return { label: "返回上级链 (RETURN)", shortLabel: "回落", tone: "info" };
  }
  return { label: upper || "自定义跳转", shortLabel: upper || "跳转", tone: "neutral" };
}

export function classifyPolicyTone(policy: string | null | undefined): SemanticTone {
  const upper = (policy ?? "").trim().toUpperCase();
  if (upper === "ACCEPT") return "success";
  if (upper === "DROP" || upper === "REJECT") return "warning";
  return "info";
}

export function formatPolicyLabel(
  chainName: string,
  policy: string | null | undefined,
  chainExistsOnHost = true,
): string {
  if (!chainExistsOnHost && chainName === "DOCKER-USER") {
    return "未启用 Docker 链";
  }
  const upper = (policy ?? "").trim().toUpperCase();
  if (upper === "ACCEPT") return "默认允许 (ACCEPT)";
  if (upper === "DROP") return "默认丢弃 (DROP)";
  if (chainName === "DOCKER-USER") return "自定义链 (RETURN 回落)";
  return upper ? `策略 ${upper}` : "自定义链";
}

export function formatProtocolAndPorts(rule: DesktopHostFirewallRule): {
  primary: string;
  secondary: string;
} {
  const proto = (rule.protocol || "all").trim().toLowerCase();
  const protoLabel = proto === "all" ? "全部协议" : proto.toUpperCase();

  if (rule.destinationPorts) {
    return {
      primary: `${proto === "all" ? "TCP/UDP" : protoLabel} ${rule.destinationPorts}`,
      secondary: rule.sourcePorts ? `源端口 ${rule.sourcePorts}` : "目标端口",
    };
  }
  if (rule.sourcePorts) {
    return {
      primary: `${proto === "all" ? "TCP/UDP" : protoLabel} 源 ${rule.sourcePorts}`,
      secondary: "源端口匹配",
    };
  }
  if (rule.connectionStates.length > 0) {
    return {
      primary: protoLabel,
      secondary: `状态 ${rule.connectionStates.join(",")}`,
    };
  }
  return {
    primary: protoLabel,
    secondary: proto === "icmp" ? "Ping / 控制报文" : "所有端口",
  };
}

export function formatScopeCell(rule: DesktopHostFirewallRule): {
  primary: string;
  secondary: string;
} {
  const srcText = isWildcardAddress(rule.source) ? "任意来源" : (rule.source ?? "");
  const extras: string[] = [];
  if (rule.inInterface) extras.push(`入网卡 ${rule.inInterface}`);
  if (rule.outInterface) extras.push(`出网卡 ${rule.outInterface}`);
  if (!isWildcardAddress(rule.destination)) extras.push(`目标 ${rule.destination}`);
  return {
    primary: srcText,
    secondary: extras.length > 0 ? extras.join(" · ") : "不限网卡与目标",
  };
}

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes) || bytes < 0) return "0 B";
  if (bytes === 0) return "0 B";
  const units = ["B", "KB", "MB", "GB", "TB"];
  const exponent = Math.max(
    0,
    Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1),
  );
  const value = bytes / 1024 ** exponent;
  const formatted =
    exponent === 0
      ? String(Math.round(value))
      : value.toFixed(value >= 100 ? 0 : value >= 10 ? 1 : 2);
  return `${formatted} ${units[exponent]}`;
}

export function formatPacketCount(packets: number | null | undefined): string {
  if (packets === null || packets === undefined || !Number.isFinite(packets) || packets < 0) {
    return "0";
  }
  if (packets < 10_000) return Math.trunc(packets).toLocaleString("en-US");
  if (packets < 1_000_000) return `${(packets / 1_000).toFixed(1)}K`;
  return `${(packets / 1_000_000).toFixed(2)}M`;
}

export function formatProtectionBadgeText(state: DesktopHostFirewallState | undefined): string {
  if (!state?.available) return "暂无管理连接信息";
  const address = state.managementClientIp ?? "未识别";
  const ports = state.protectedPorts.join("/") || "未识别";
  return `预检管理连接 · IP ${address} · 管理端口 ${ports}`;
}

export function createEmptyRuleForm(
  chain: "INPUT" | "DOCKER-USER" | "OUTPUT" = "INPUT",
): RuleEditorFormModel {
  return {
    chain,
    target: "ACCEPT",
    placement: "append",
    servicePreset: "web",
    protocol: "tcp",
    destinationPorts: "80,443",
    allPorts: false,
    sourceMode: "any",
    sourceAddress: "",
    destinationMode: "any",
    destinationAddress: "",
    inInterface: "",
    outInterface: "",
    sourcePorts: "",
    connectionStates: [],
    comment: "",
  };
}

export function detectServicePreset(
  protocol: string,
  destinationPorts: string | null | undefined,
): ServicePresetKey {
  const proto = (protocol || "all").trim().toLowerCase();
  const ports = (destinationPorts ?? "").trim().replace(/\s+/g, "");
  if (proto === "icmp" && !ports) return "icmp-ping";
  if (proto === "all" && !ports) return "all-traffic";
  for (const option of SERVICE_PRESET_OPTIONS) {
    if (option.key === "custom" || option.key === "all-traffic" || option.key === "icmp-ping") {
      continue;
    }
    if (option.protocol === proto && option.ports === ports) {
      return option.key;
    }
  }
  return ports ? "custom" : proto === "all" ? "all-traffic" : "custom";
}

export function ruleRowToEditorForm(row: FirewallRuleRow): RuleEditorFormModel {
  const editableChain: "INPUT" | "DOCKER-USER" | "OUTPUT" =
    row.chain === "OUTPUT" ? "OUTPUT" : row.chain === "DOCKER-USER" ? "DOCKER-USER" : "INPUT";
  const targetUpper = row.target.trim().toUpperCase();
  const target: DesktopHostFirewallTarget =
    targetUpper === "DROP" || targetUpper === "REJECT" ? targetUpper : "ACCEPT";
  const rawProto = (row.protocol || "all").trim().toLowerCase();
  const protocol: DesktopHostFirewallProtocol =
    rawProto === "tcp" || rawProto === "udp" || rawProto === "icmp" ? rawProto : "all";

  const src = parseNegatedField(row.source);
  const sourceMode: RuleSourceMode = isWildcardAddress(row.source)
    ? "any"
    : src.negated
      ? "except"
      : "specific";

  const dst = parseNegatedField(row.destination);
  const destinationMode: RuleSourceMode = isWildcardAddress(row.destination)
    ? "any"
    : dst.negated
      ? "except"
      : "specific";

  return {
    chain: editableChain,
    target,
    placement: "append",
    servicePreset: detectServicePreset(protocol, row.destinationPorts),
    protocol,
    destinationPorts: (row.destinationPorts ?? "").trim(),
    allPorts: !row.destinationPorts,
    sourceMode,
    sourceAddress: sourceMode === "any" ? "" : src.address,
    destinationMode,
    destinationAddress: destinationMode === "any" ? "" : dst.address,
    inInterface: (row.inInterface ?? "").trim(),
    outInterface: (row.outInterface ?? "").trim(),
    sourcePorts: (row.sourcePorts ?? "").trim(),
    connectionStates: [...row.connectionStates],
    comment: (row.comment ?? "").trim(),
  };
}

export function validateRuleEditorForm(model: RuleEditorFormModel): RuleEditorValidationErrors {
  const errors: RuleEditorValidationErrors = {};

  if (model.sourceMode !== "any") {
    if (!model.sourceAddress.trim()) {
      errors.sourceAddress = "请输入指定 IP 地址或 CIDR 网段（如 10.99.0.0/24）";
    } else if (!isValidAddressOrCidr(model.sourceAddress)) {
      errors.sourceAddress = "IP 或网段格式不正确，示例：10.99.0.5 或 10.99.0.0/24";
    }
  }

  if (model.destinationMode !== "any") {
    if (!model.destinationAddress.trim()) {
      errors.destinationAddress = "请输入目标 IP 地址或 CIDR 网段";
    } else if (!isValidAddressOrCidr(model.destinationAddress)) {
      errors.destinationAddress = "目标 IP 或网段格式不正确";
    }
  }

  const dstPorts = model.destinationPorts.trim();
  if (dstPorts) {
    if (model.protocol !== "tcp" && model.protocol !== "udp") {
      errors.destinationPorts = "指定端口号时传输协议必须选择 TCP 或 UDP";
    } else if (!isValidPortExpression(dstPorts)) {
      errors.destinationPorts = "端口格式无效，支持 80、80,443 或连续范围 8000:8010（1-65535）";
    }
  } else if (!model.allPorts && (model.protocol === "tcp" || model.protocol === "udp")) {
    errors.destinationPorts = "请输入目标端口，或明确选择全部端口";
  }

  const srcPorts = model.sourcePorts.trim();
  if (srcPorts) {
    if (model.protocol !== "tcp" && model.protocol !== "udp") {
      errors.sourcePorts = "指定源端口时传输协议必须选择 TCP 或 UDP";
    } else if (!isValidPortExpression(srcPorts)) {
      errors.sourcePorts = "源端口格式无效，支持单端口、逗号多端口或冒号区间";
    }
  }

  const inIface = parseNegatedField(model.inInterface);
  if (inIface.address && !INTERFACE_PATTERN.test(inIface.address)) {
    errors.inInterface = "入站网卡名仅支持字母、数字及 . _ + -（如 lo、eth0）";
  }

  const outIface = parseNegatedField(model.outInterface);
  if (outIface.address && !INTERFACE_PATTERN.test(outIface.address)) {
    errors.outInterface = "出站网卡名仅支持字母、数字及 . _ + -（如 eth0、docker0）";
  }

  if (model.comment.length > 200 || /[\r\n\0]/.test(model.comment)) {
    errors.comment = "备注说明不能超过 200 个字符且不能包含换行符";
  }

  return errors;
}

export function editorFormToRuleRow(
  form: RuleEditorFormModel,
  existing?: FirewallRuleRow,
): FirewallRuleRow {
  const source = composeAddressByMode(form.sourceMode, form.sourceAddress);
  const destination = composeAddressByMode(form.destinationMode, form.destinationAddress);
  const dstPorts =
    form.protocol === "tcp" || form.protocol === "udp"
      ? form.destinationPorts.trim() || null
      : null;
  const srcPorts =
    form.protocol === "tcp" || form.protocol === "udp" ? form.sourcePorts.trim() || null : null;
  const inInterface = form.chain === "OUTPUT" ? null : form.inInterface.trim() || null;
  const outInterface = form.chain === "INPUT" ? null : form.outInterface.trim() || null;
  const connectionStates = form.connectionStates
    .map((s) => s.trim().toUpperCase())
    .filter((s) => CONNTRACK_TOKEN_PATTERN.test(s));
  const comment = form.comment.replace(/[\r\n\0]/g, " ").trim() || null;

  const specInput = {
    chain: form.chain,
    target: form.target,
    protocol: form.protocol,
    source,
    destination,
    inInterface,
    outInterface,
    sourcePorts: srcPorts,
    destinationPorts: dstPorts,
    connectionStates,
    comment,
  };

  const isAntiLockout =
    inInterface === "lo" || (connectionStates.includes("ESTABLISHED") && form.target === "ACCEPT");

  return {
    id: existing?.id ?? nextDraftRuleId(form.chain),
    chain: form.chain,
    index: existing?.index ?? 1,
    target: form.target,
    protocol: form.protocol,
    source,
    destination,
    inInterface,
    outInterface,
    sourcePorts: srcPorts,
    destinationPorts: dstPorts,
    connectionStates,
    comment,
    rawSpec: compilePreviewRawSpec(specInput),
    packets: existing?.packets ?? 0,
    bytes: existing?.bytes ?? 0,
    editable: true,
    protected: isAntiLockout,
    humanSummary: buildClientHumanSummary(specInput),
    origin: existing && existing.origin !== "draft-added" ? "draft-edited" : "draft-added",
    dirty: true,
  };
}

export function reindexChainRules(
  rules: readonly FirewallRuleRow[],
  chainName: string,
): FirewallRuleRow[] {
  return rules.map((rule, idx) => ({
    ...rule,
    chain: chainName,
    index: idx + 1,
  }));
}

function normalizePolicyValue(policy: string | null | undefined): DesktopHostFirewallPolicy | null {
  const upper = (policy ?? "").trim().toUpperCase();
  if (upper === "ACCEPT" || upper === "DROP") return upper;
  return null;
}

export function normalizeStateToDraftChains(state: DesktopHostFirewallState): FirewallChainDraft[] {
  const byName = new Map<string, DesktopHostFirewallChain>();
  for (const chain of state.chains) {
    byName.set(chain.name.toUpperCase(), chain);
  }

  const result: FirewallChainDraft[] = [];
  const emitted = new Set<string>();

  for (const meta of PRIMARY_CHAIN_TABS) {
    const serverChain = byName.get(meta.name);
    emitted.add(meta.name);
    if (serverChain) {
      result.push({
        name: serverChain.name,
        table: serverChain.table || "filter",
        policy: normalizePolicyValue(serverChain.policy),
        packets: serverChain.packets,
        bytes: serverChain.bytes,
        serverEditable: serverChain.editable,
        draftEditable: meta.draftEditable && serverChain.editable,
        rules: reindexChainRules(
          serverChain.rules.map((rule) => ({
            ...rule,
            connectionStates: [...rule.connectionStates],
            origin: "server" as const,
            dirty: false,
          })),
          serverChain.name,
        ),
      });
    } else {
      result.push({
        name: meta.name,
        table: "filter",
        policy: null,
        packets: 0,
        bytes: 0,
        serverEditable: false,
        draftEditable: false,
        rules: [],
      });
    }
  }

  for (const chain of state.chains) {
    const upper = chain.name.toUpperCase();
    if (emitted.has(upper)) continue;
    emitted.add(upper);
    result.push({
      name: chain.name,
      table: chain.table || "filter",
      policy: normalizePolicyValue(chain.policy),
      packets: chain.packets,
      bytes: chain.bytes,
      serverEditable: chain.editable,
      draftEditable: false,
      rules: reindexChainRules(
        chain.rules.map((rule) => ({
          ...rule,
          connectionStates: [...rule.connectionStates],
          origin: "server" as const,
          dirty: false,
        })),
        chain.name,
      ),
    });
  }

  return result;
}

export function cloneDraftChains(chains: readonly FirewallChainDraft[]): FirewallChainDraft[] {
  return chains.map((chain) => ({
    ...chain,
    rules: chain.rules.map((rule) => ({
      ...rule,
      connectionStates: [...rule.connectionStates],
    })),
  }));
}

export function ruleSemanticFingerprint(rule: DesktopHostFirewallRule): string {
  if (!rule.editable) {
    return `raw:${rule.rawSpec.trim()}`;
  }
  return JSON.stringify([
    rule.chain.toUpperCase(),
    rule.target.toUpperCase(),
    (rule.protocol || "all").toLowerCase(),
    rule.source ?? "",
    rule.destination ?? "",
    rule.inInterface ?? "",
    rule.outInterface ?? "",
    rule.sourcePorts ?? "",
    rule.destinationPorts ?? "",
    [...rule.connectionStates].map((s) => s.toUpperCase()).sort(),
    rule.comment ?? "",
  ]);
}

export function computeFirewallDiff(
  baselineChains: readonly FirewallChainDraft[],
  draftChains: readonly FirewallChainDraft[],
): FirewallDiffSummary {
  const baselineByName = new Map(baselineChains.map((c) => [c.name, c]));
  const policyChanges: FirewallPolicyDiffItem[] = [];
  const ruleChanges: FirewallRuleDiffItem[] = [];
  const reorderedChains: string[] = [];

  for (const draft of draftChains) {
    if (!draft.draftEditable) continue;
    const base = baselineByName.get(draft.name);
    const basePolicy = base?.policy ?? null;
    if (basePolicy !== draft.policy) {
      policyChanges.push({
        chain: draft.name,
        before: basePolicy,
        after: draft.policy,
      });
    }

    const baseRules = base?.rules ?? [];
    const baseById = new Map(baseRules.map((r) => [r.id, r]));
    const draftById = new Map(draft.rules.map((r) => [r.id, r]));

    for (const rule of draft.rules) {
      const prev = baseById.get(rule.id);
      if (!prev) {
        ruleChanges.push({
          kind: "added",
          chain: draft.name,
          index: rule.index,
          humanSummary: rule.humanSummary,
          rawSpec: rule.rawSpec,
        });
      } else if (ruleSemanticFingerprint(prev) !== ruleSemanticFingerprint(rule)) {
        ruleChanges.push({
          kind: "modified",
          chain: draft.name,
          index: rule.index,
          humanSummary: rule.humanSummary,
          rawSpec: rule.rawSpec,
          previousSummary: prev.humanSummary,
        });
      }
    }

    for (const prev of baseRules) {
      if (!draftById.has(prev.id)) {
        ruleChanges.push({
          kind: "removed",
          chain: draft.name,
          index: prev.index,
          humanSummary: prev.humanSummary,
          rawSpec: prev.rawSpec,
        });
      }
    }

    const keptBaseIds = baseRules.filter((r) => draftById.has(r.id)).map((r) => r.id);
    const keptDraftIds = draft.rules.filter((r) => baseById.has(r.id)).map((r) => r.id);
    const orderChanged =
      keptBaseIds.length === keptDraftIds.length &&
      keptBaseIds.some((id, idx) => id !== keptDraftIds[idx]);

    if (orderChanged) {
      reorderedChains.push(draft.name);
    }
  }

  const totalChanges = policyChanges.length + ruleChanges.length + reorderedChains.length;
  return {
    hasChanges: totalChanges > 0,
    totalChanges,
    policyChanges,
    ruleChanges,
    reorderedChains,
  };
}

export function toRuleMutationInput(rule: FirewallRuleRow): DesktopHostFirewallRuleInput {
  const target = rule.target.trim().toUpperCase() || "ACCEPT";
  const output: DesktopHostFirewallRuleInput = { target };

  if (rule.id && rule.id.length <= 128) {
    output.id = rule.id;
  }
  if (rule.chain && CHAIN_NAME_PATTERN.test(rule.chain)) {
    output.chain = rule.chain;
  }

  // Complex server rules (editable === false) must preserve rawSpec verbatim without structured re-compilation
  if (!rule.editable && rule.rawSpec.trim()) {
    output.rawSpec = rule.rawSpec.trim().slice(0, 1024);
    return output;
  }

  const proto = (rule.protocol || "all").trim().toLowerCase();
  if (proto && proto.length <= 32 && !/\s/.test(proto)) {
    output.protocol = proto;
  }
  if (rule.source && rule.source.trim()) {
    output.source = rule.source.trim().slice(0, 128);
  }
  if (rule.destination && rule.destination.trim()) {
    output.destination = rule.destination.trim().slice(0, 128);
  }
  if (rule.inInterface && rule.inInterface.trim()) {
    output.inInterface = rule.inInterface.trim().slice(0, 128);
  }
  if (rule.outInterface && rule.outInterface.trim()) {
    output.outInterface = rule.outInterface.trim().slice(0, 128);
  }
  if (rule.sourcePorts && rule.sourcePorts.trim()) {
    output.sourcePorts = rule.sourcePorts.trim().slice(0, 128);
  }
  if (rule.destinationPorts && rule.destinationPorts.trim()) {
    output.destinationPorts = rule.destinationPorts.trim().slice(0, 128);
  }

  const states = rule.connectionStates
    .map((s) => s.trim().toUpperCase())
    .filter((s) => CONNTRACK_TOKEN_PATTERN.test(s))
    .slice(0, 16);
  if (states.length > 0) {
    output.connectionStates = states;
  }

  if (rule.comment && rule.comment.trim()) {
    output.comment = rule.comment
      .replace(/[\r\n\0]/g, " ")
      .trim()
      .slice(0, 256);
  }

  return output;
}

export function buildMutationInput(
  draftChains: readonly FirewallChainDraft[],
  options: {
    ensureAntiLockout?: boolean;
    timeoutSeconds?: number;
  } = {},
): DesktopHostFirewallMutationInput {
  const chains: DesktopHostFirewallChainInput[] = [];

  for (const chain of draftChains) {
    if (!chain.draftEditable) continue;
    if (!CHAIN_NAME_PATTERN.test(chain.name)) continue;
    if (chain.name !== "INPUT" && chain.name !== "OUTPUT") continue;

    const chainInput: DesktopHostFirewallChainInput = {
      name: chain.name,
      rules: chain.rules.map(toRuleMutationInput),
    };
    if (chain.policy === "ACCEPT" || chain.policy === "DROP") {
      chainInput.policy = chain.policy;
    }
    chains.push(chainInput);
  }

  if (chains.length === 0) {
    throw new Error("没有可修改的规则链，请刷新后重试");
  }

  const timeout = Math.min(
    300,
    Math.max(10, Math.trunc(options.timeoutSeconds ?? DEFAULT_ROLLBACK_TIMEOUT_SECONDS)),
  );

  return {
    chains,
    timeoutSeconds: timeout,
    ensureAntiLockout: Boolean(options.ensureAntiLockout),
  };
}

export function parseFirewallPrefillIntent(
  params?: DesktopOpenParams | null,
): DesktopPrefillFirewallPortIntent | null {
  const parsed = parseAppIntent(params);
  return parsed?.intent === "prefill-firewall-port" ? parsed : null;
}

export function createPrefilledRuleForm(
  intent: Pick<DesktopPrefillFirewallPortIntent, "port" | "protocol">,
  chain: "INPUT" | "DOCKER-USER" | "OUTPUT" = "INPUT",
): RuleEditorFormModel {
  const destinationPorts = String(intent.port);
  return {
    ...createEmptyRuleForm(chain),
    target: "ACCEPT",
    protocol: intent.protocol,
    destinationPorts,
    servicePreset: detectServicePreset(intent.protocol, destinationPorts),
    connectionStates: [],
  };
}
