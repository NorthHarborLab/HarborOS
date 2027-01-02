import { createTranslator } from "@mistyberry/desktop-sdk/ui/locale";
import type { LadderAppBinding, LadderPolicy } from "@mistyberry/desktop-sdk";

type Failure = "reject" | "direct";
export type RoutedBinding = LadderAppBinding & {
  fallback?: "auto" | "group" | "locked";
  allFailed?: "inherit" | Failure;
};
export type RoutedPolicy = LadderPolicy & {
  settings: { allFailed?: Failure };
};

export const fallbackText = createTranslator({
  scope: { "zh-CN": "节点故障时", "en-US": "If a proxy fails" },
  auto: { "zh-CN": "允许切换到 Auto 和其他代理", "en-US": "Allow Auto and other proxies" },
  group: { "zh-CN": "仅切换到组内节点", "en-US": "Stay in this group" },
  locked: { "zh-CN": "锁定此节点，断线即拒绝", "en-US": "Pin this proxy and block on failure" },
  lockHint: {
    "zh-CN": "优先于普通分流规则。节点失效时拒绝连接，不会更换节点或直连。",
    "en-US":
      "Overrides regular routing rules. If this proxy fails, block connections without switching proxies or going direct.",
  },
  forced: { "zh-CN": "强制绑定，优先于目标规则", "en-US": "Override destination rules" },
  allFailed: { "zh-CN": "所有候选节点失效时", "en-US": "When all eligible proxies fail" },
  global: { "zh-CN": "全部代理失效时", "en-US": "When all proxies fail" },
  inherit: { "zh-CN": "跟随全局设置", "en-US": "Use global setting" },
  reject: { "zh-CN": "拒绝连接", "en-US": "Block connections" },
  direct: { "zh-CN": "允许直连", "en-US": "Allow direct access" },
  warning: {
    "zh-CN": "直连会向目标网站暴露本机出口 IP。",
    "en-US": "Direct access exposes your network's public IP to the destination.",
  },
  missing: {
    "zh-CN": "原节点已失效，保持拒绝连接",
    "en-US": "Original proxy unavailable. Connections remain blocked.",
  },
  publishWarning: {
    "zh-CN": "部分代理策略已允许在全部候选节点失效时直连。",
    "en-US": "Some proxy policies allow direct access if all eligible proxies fail.",
  },
});

export function failureMode(policy: RoutedPolicy, binding?: RoutedBinding): Failure {
  if (binding?.fallback === "locked") return "reject";
  if (binding?.allFailed && binding.allFailed !== "inherit") return binding.allFailed;
  return policy.settings.allFailed ?? "reject";
}

export function isProxy(outbound: string) {
  return !!outbound && outbound !== "REJECT" && outbound !== "DIRECT";
}

export function allowsDirect(policy: RoutedPolicy) {
  return (
    failureMode(policy) === "direct" ||
    policy.bindings.some((b) => isProxy(b.outbound) && failureMode(policy, b) === "direct")
  );
}

export function bindingPolicy(policy: RoutedPolicy, path: string) {
  const binding: RoutedBinding | undefined = policy.bindings.find((b) => b.path === path);
  if (!binding || !isProxy(binding.outbound)) return "";
  if (binding.fallback === "locked") return fallbackText("locked");
  return (
    fallbackText(binding.fallback ?? "auto") + " · " + fallbackText(failureMode(policy, binding))
  );
}
