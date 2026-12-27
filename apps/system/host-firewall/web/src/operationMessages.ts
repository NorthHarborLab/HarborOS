import { createTranslator } from "@harbor/desktop-sdk";

const messages = {
  rollbackTimeout: {
    "zh-CN": "30 秒确认窗口已到期，守护进程正在自动回滚至变更前安全快照…",
    "en-US": "The 30-second confirmation window expired. Restoring the previous firewall rules…",
  },
  draftDiscarded: {
    "zh-CN": "已放弃未应用的本地防火墙规则草稿",
    "en-US": "Discarded the unapplied firewall draft",
  },
  ruleRemoved: {
    "zh-CN": "已从 {0} 草稿移除规则 #{1}（点击“预检并应用变更”后生效）",
    "en-US": "Removed rule #{1} from the {0} draft. Check and apply the changes to activate them.",
  },
  manageDenied: {
    "zh-CN": "当前账号缺少防火墙管理权限 (host.firewall/manage)，无法新增放行规则",
    "en-US": "Adding allow rules requires host.firewall/manage",
  },
  duplicate: {
    "zh-CN": "规则已存在，无需重复添加",
    "en-US": "This rule already exists",
  },
  rulesAdded: {
    "zh-CN": "已将 {0} 条规则加入草稿，预检并应用后生效",
    "en-US": "Added {0} rules to the draft. Check and apply to activate them.",
  },
  lockoutCheck: {
    "zh-CN": "当前变更未通过防自锁死预检，无法直接应用",
    "en-US": "The changes failed the lockout check and cannot be applied",
  },
  confirmed: {
    "zh-CN": "已确认保留新防火墙规则，30 秒自动回滚保护已解除",
    "en-US": "Firewall changes confirmed. The 30-second automatic rollback is no longer active.",
  },
  restored: {
    "zh-CN": "已立即回滚防火墙至变更前的安全规则快照",
    "en-US": "Restored the previous firewall rules",
  },
  elevated: {
    "zh-CN": "已开启短时 Sudo 管理员提权",
    "en-US": "Temporary Sudo access granted",
  },
  dropped: {
    "zh-CN": "已退出 Sudo 提权状态",
    "en-US": "Sudo access ended",
  },
  refreshFailed: {
    "zh-CN": "权限刷新失败，请重新打开 Harbor FW",
    "en-US": "Could not refresh permissions. Reopen Harbor FW.",
  },
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}
