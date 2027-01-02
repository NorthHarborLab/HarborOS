import { routeName } from "../helpers/engineRoutes";
import { tAgent } from "../agentLocale";
import type {
  BranchCreateDraft,
  DesktopDevEffortLevel,
  DesktopDevEngineKind,
  DesktopDevSessionMode,
  DesktopDevSessionStatus,
  ProjectFormDraft,
  RemoteFormDraft,
  SemanticTone,
  SshKeyGenerateDraft,
  WorkspaceFormDraft,
} from "./types";

export const STORAGE_KEYS = {
  rightActiveTab: "mistyberry:dev-workbench:right-tab:v1",
  activeProjectId: "mistyberry:dev-workbench:active-project:v1",
  activeWorkspaceMap: "mistyberry:dev-workbench:active-workspace-map:v1",
  activeSessionMap: "mistyberry:dev-workbench:active-session-map:v1",
  pullRebase: "mistyberry:dev-workbench:git-pull-rebase:v1",
} as const;

export const ENGINE_OPTIONS: ReadonlyArray<{
  value: DesktopDevEngineKind;
  label: string;
  shortLabel: string;
}> = [
  { value: "agy", label: "Antigravity (agy)", shortLabel: "agy" },
  { value: "codex", label: "Codex (codex)", shortLabel: "codex" },
  { value: "opencode", label: "OpenCode", shortLabel: "OpenCode" },
  { value: "deepseek-harness", label: "DeepSeek Harness", shortLabel: "DeepSeek" },
  { value: "cursor", label: "Cursor", shortLabel: "Cursor" },
];

export const EFFORT_OPTIONS: ReadonlyArray<{
  value: DesktopDevEffortLevel;
  label: string;
  shortLabel: string;
}> = [
  { value: "low", label: "低推理 (low)", shortLabel: "low" },
  { value: "medium", label: "均衡推理 (medium)", shortLabel: "medium" },
  { value: "high", label: "深度推理 (high)", shortLabel: "high" },
  { value: "xhigh", label: "极限推理 (xhigh)", shortLabel: "xhigh" },
];

export const MODE_OPTIONS: ReadonlyArray<{
  value: DesktopDevSessionMode;
  label: string;
  shortLabel: string;
  description: string;
}> = [
  {
    value: "plan",
    label: "只读规划 (plan)",
    shortLabel: "只读规划",
    description: "分析代码结构与设计方案，高危命令与写操作挂起等待审批",
  },
  {
    value: "accept-edits",
    label: "自动改文件 (accept-edits)",
    shortLabel: "自动改文件",
    description: "允许在当前 Worktree 内直接修改源码文件，命令按策略受控执行",
  },
  {
    value: "auto",
    label: "自动执行 (auto)",
    shortLabel: "自动执行",
    description: "在隔离工作区内自动完成文件编辑、测试运行与多步验证",
  },
];

export function createDefaultProjectDraft(): ProjectFormDraft {
  return {
    name: "",
    rootPath: "",
    defaultEngine: "agy",
    defaultModel: "",
    defaultEffort: "high",
    defaultMode: "accept-edits",
    apiKeySecretReference: "",
    gitAuthMode: "default",
    gitSshKeyName: "",
    gitSecretReference: "",
  };
}

export function createDefaultWorkspaceDraft(): WorkspaceFormDraft {
  return {
    branchName: "",
    name: "",
    baseRef: "",
  };
}

export function createDefaultBranchDraft(): BranchCreateDraft {
  return {
    branch: "",
    startPoint: "",
  };
}

export function createDefaultRemoteDraft(): RemoteFormDraft {
  return {
    name: "origin",
    url: "",
  };
}

export function createDefaultSshKeyDraft(): SshKeyGenerateDraft {
  return {
    name: "id_ed25519_mistyberry",
    comment: "",
  };
}

export function chatEngineName(engine: DesktopDevEngineKind) {
  return engine === "custom" ? "自定义 AI" : routeName(engine);
}

export function formatEngineLabel(engine: DesktopDevEngineKind): string {
  if (engine === "custom") return "自定义 AI";
  return ENGINE_OPTIONS.find((item) => item.value === engine)?.label ?? routeName(engine);
}

export function formatModeLabel(mode: DesktopDevSessionMode): string {
  switch (mode) {
    case "default":
      return tAgent("原生模式（可写）", "Native (write access)");
    case "sandbox":
      return tAgent("隔离任务", "Sandbox");
    case "plan":
      return tAgent("只读规划", "Plan");
    case "accept-edits":
      return tAgent("自动改文件", "Accept edits");
    case "auto":
      return tAgent("自动执行", "Auto");
  }
}

export function formatEffortLabel(effort: DesktopDevEffortLevel | null | undefined): string {
  if (!effort) return "medium";
  return effort;
}

export function formatSessionStatusMeta(status: DesktopDevSessionStatus): {
  label: string;
  tone: SemanticTone;
} {
  switch (status) {
    case "running":
      return { label: tAgent("运行中", "Running"), tone: "info" };
    case "waiting-approval":
      return { label: tAgent("待审批", "Waiting approval"), tone: "warning" };
    case "completed":
      return { label: tAgent("已完成", "Completed"), tone: "success" };
    case "failed":
      return { label: tAgent("失败", "Failed"), tone: "danger" };
    case "interrupted":
      return { label: tAgent("已中断", "Interrupted"), tone: "neutral" };
    case "idle":
    default:
      return { label: tAgent("空闲", "Idle"), tone: "neutral" };
  }
}

export {
  GIT_AUTH_MODE_OPTIONS,
  formatGitAuthModeLabel,
} from "@mistyberry/dev-editor/helpers/gitReview";
