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

export const FOUNDATION_MODULES: readonly FoundationModuleMeta[] = [
  {
    appId: "harbor-identity",
    name: "身份与权限",
    summary: "账号认证、角色授权、会话与受信任设备",
    recoveryHint: "请检查身份模块与数据库连接；登录、鉴权和权限目录读取可能受影响。",
  },
  {
    appId: "harbor-secrets",
    name: "密钥库",
    summary: "个人与服务分区加密密钥库、三级硬件/主密码保护与短期 SSH CA",
    recoveryHint: "请检查密钥库模块与密钥保护器状态；密钥引用读取与 SSH 证书签发可能受影响。",
  },
  {
    appId: "harbor-packages",
    name: "桌面应用包",
    summary: "桌面应用包登记、版本管理与跨源静态资源分发",
    recoveryHint: "请检查桌面应用包模块与对象存储逻辑桶；应用安装与静态资源加载可能受影响。",
  },
  {
    appId: "harbor-audit",
    name: "系统审计",
    summary: "人员审计、系统操作审计、导出任务与审计配置",
    recoveryHint: "请检查审计模块与存储状态；审计检索、导出与保留清理可能延迟。",
  },
  {
    appId: "harbor-notification",
    name: "消息与通知",
    summary: "站内通知中心、通知渠道、发送账号与业务模板",
    recoveryHint: "请检查通知模块与外部发送渠道配置；站内消息和外部通知分发可能受影响。",
  },
  {
    appId: "harbor-ai",
    name: "AI 服务",
    summary: "模型供应商路由、对话演练、调用记录与异步任务",
    recoveryHint: "请检查 AI 模块与上游供应商连通性；模型调用与异步生成任务可能延迟。",
  },
  {
    appId: "harbor-storage",
    name: "文件与对象存储",
    summary: "本机文件、对象文件管理、逻辑桶与存储供应商",
    recoveryHint: "请检查存储模块、本地挂载点与对象存储桶连通性；文件上传下载可能受阻。",
  },
  {
    appId: "harbor-tasks",
    name: "任务调度",
    summary: "进程内定时调度、后台作业编排与执行状态",
    recoveryHint: "请检查任务调度模块与执行队列；周期性后台作业可能暂停触发。",
  },
  {
    appId: "harbor-host",
    name: "宿主机服务",
    summary: "单机宿主工作台、系统运行态探针与本地运维桥接",
    recoveryHint: "请检查单体宿主进程与本地系统服务权限；宿主状态与运维操作可能不可用。",
  },
  {
    appId: "harbor-dev-agent",
    name: "研发工作台",
    summary: "AI 研发会话、Git 协同、在线代码编辑、数据库与接口调试",
    recoveryHint: "请检查研发工作台模块与本机工具链状态；研发会话与工程调试可能受影响。",
  },
];

const moduleMap = new Map<string, FoundationModuleMeta>(
  FOUNDATION_MODULES.map((item) => [item.appId, item]),
);

export function serviceMeta(appId: string): FoundationModuleMeta {
  return (
    moduleMap.get(appId) ?? {
      appId,
      name: "扩展模块",
      summary: "内嵌扩展运行模块",
      recoveryHint: "请记录模块编号并检查单体宿主近期运行日志与就绪探针。",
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
    if (!FOUNDATION_MODULES.some((item) => item.appId === service.appId)) {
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
