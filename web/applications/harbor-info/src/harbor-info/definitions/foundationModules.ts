import type { DesktopSystemStatus } from "@harbor/desktop-sdk";

type DesktopServiceStatus = DesktopSystemStatus["services"][number];

export interface FoundationModuleMeta {
  readonly appId: string;
  readonly name: string;
  readonly summary: string;
  readonly recoveryHint: string;
}

export interface AggregatedModuleStatus extends FoundationModuleMeta {
  readonly ready: boolean;
  readonly reported: boolean;
}

export interface AggregatedSystemStatus {
  readonly ready: boolean;
  readonly foundationTotal: number;
  readonly foundationReadyCount: number;
  readonly degradedCount: number;
  readonly modules: AggregatedModuleStatus[];
}

function t(zhCN: string, enUS: string): string {
  return typeof document !== "undefined" && /^en(?:-|$)/i.test(document.documentElement.lang)
    ? enUS
    : zhCN;
}

export const FOUNDATION_MODULES: readonly FoundationModuleMeta[] = [
  {
    appId: "coreDb",
    name: t("核心身份库", "Core identity database"),
    summary: t(
      "存储账号、登录会话与应用授权。",
      "Stores accounts, sign-in sessions and app grants.",
    ),
    recoveryHint: t(
      "检查 os_core.db 的访问权限和账号表迁移日志。",
      "Check access to os_core.db and the account table migration logs.",
    ),
  },
  {
    appId: "secretsDb",
    name: t("加密凭据库", "Encrypted credential database"),
    summary: t(
      "保存加密的密钥、密码和其他凭据。",
      "Stores encrypted keys, passwords and other credentials.",
    ),
    recoveryHint: t(
      "检查 os_secrets.db 是否可读，并查看凭据表迁移日志。",
      "Check read access to os_secrets.db and the credential table migration logs.",
    ),
  },
  {
    appId: "opsDb",
    name: t("宿主机运维库", "Host operations database"),
    summary: t(
      "存储通知渠道、防火墙规则和网关路由等运维数据。",
      "Stores notification channels, firewall rules and gateway routes.",
    ),
    recoveryHint: t(
      "检查 os_ops.db 的访问权限和通知渠道表迁移日志。",
      "Check access to os_ops.db and the notification channel table migration logs.",
    ),
  },
  {
    appId: "aiDb",
    name: t("AI 路由与账本库", "AI routing and usage database"),
    summary: t(
      "存储模型供应商、路由配置与调用用量记录。",
      "Stores model providers, routing settings and usage records.",
    ),
    recoveryHint: t(
      "检查 os_ai.db 是否可读，并查看供应商表迁移日志。",
      "Check read access to os_ai.db and the provider table migration logs.",
    ),
  },
  {
    appId: "auditStore",
    name: t("月度滚动审计库", "Monthly audit store"),
    summary: t(
      "按 UTC 月份分库保存系统操作审计记录。",
      "Stores system audit records in a separate database for each UTC month.",
    ),
    recoveryHint: t(
      "检查审计目录的可用空间与读写权限，确认当月 os_audit_YYYY_MM.db 可打开。",
      "Check free space and permissions in the audit directory and verify that this month's os_audit_YYYY_MM.db opens.",
    ),
  },
  {
    appId: "hostAgent",
    name: t("宿主机特权守护进程", "Privileged host agent"),
    summary: t(
      "通过本地套接字接收内核请求，执行宿主机特权操作。",
      "Performs privileged host operations requested by the kernel over a local socket.",
    ),
    recoveryHint: t(
      "检查 HostAgent 服务状态、套接字权限和响应超时日志。",
      "Check the HostAgent service, socket permissions and timeout logs.",
    ),
  },
  {
    appId: "packageSupervisor",
    name: t("软件包按需监管器", "On-demand package supervisor"),
    summary: t(
      "按需启动软件包后端，转发请求并回收空闲进程。",
      "Starts package backends on demand, forwards requests and stops idle processes.",
    ),
    recoveryHint: t(
      "查看内核中 AppProcessSupervisor 的启动和停止日志，确认监管服务正在运行。",
      "Check the kernel's AppProcessSupervisor startup and shutdown logs and verify that the supervisor is running.",
    ),
  },
  {
    appId: "cronScheduler",
    name: t("周期任务调度器", "Periodic job scheduler"),
    summary: t(
      "按 Cron 表达式触发到期任务并记录执行结果。",
      "Runs jobs when their cron schedules are due and records the results.",
    ),
    recoveryHint: t(
      "查看 CronSchedulerService 异常日志，检查核心库中的 cron_jobs 和 cron_runs 表。",
      "Review CronSchedulerService errors and check cron_jobs and cron_runs in the core database.",
    ),
  },
];

const moduleMap = new Map<string, FoundationModuleMeta>(
  FOUNDATION_MODULES.map((item) => [item.appId, item]),
);

export function serviceMeta(appId: string): FoundationModuleMeta {
  return (
    moduleMap.get(appId) ?? {
      appId,
      name: t("扩展模块", "Extension"),
      summary: t("由内核报告的扩展服务。", "An additional service reported by the kernel."),
      recoveryHint: t(
        "记录服务编号并检查内核日志与就绪探针。",
        "Record the service ID and check the kernel logs and readiness probe.",
      ),
    }
  );
}

export function aggregateSystemStatus(status: DesktopSystemStatus): AggregatedSystemStatus {
  const byId = new Map<string, DesktopServiceStatus>();
  for (const service of status.services) {
    byId.set(service.appId, service);
  }

  const modules: AggregatedModuleStatus[] = FOUNDATION_MODULES.map((meta) => {
    const reported = byId.get(meta.appId);
    return {
      ...meta,
      ready: reported?.ready === true,
      reported: reported !== undefined,
    };
  });

  for (const service of status.services) {
    if (!moduleMap.has(service.appId)) {
      modules.push({
        ...serviceMeta(service.appId),
        appId: service.appId,
        ready: service.ready,
        reported: true,
      });
    }
  }

  const foundationReadyCount = FOUNDATION_MODULES.filter(
    (meta) => byId.get(meta.appId)?.ready === true,
  ).length;
  const degradedCount = modules.filter((item) => !item.ready).length;

  return {
    ready: status.ready && degradedCount === 0,
    foundationTotal: FOUNDATION_MODULES.length,
    foundationReadyCount,
    degradedCount,
    modules,
  };
}
