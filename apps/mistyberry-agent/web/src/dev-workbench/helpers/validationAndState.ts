import { validateGitBranchLike } from "@mistyberry/dev-editor/helpers/gitReview";
import type {
  DesktopCreateDevProjectInput,
  DesktopCreateDevWorkspaceInput,
  DesktopUpdateDevProjectInput,
} from "@mistyberry/desktop-sdk";
import type {
  DesktopDevPendingApproval,
  DesktopDevSession,
  DesktopDevSessionStatus,
  ProjectFormDraft,
  ProjectFormErrors,
  WorkspaceFormDraft,
  WorkspaceFormErrors,
} from "../definitions/types";

export function isSessionActive(status: DesktopDevSessionStatus | null | undefined): boolean {
  return status === "running" || status === "waiting-approval";
}

export function isSessionWaitingApproval(
  session: DesktopDevSession | null | undefined,
): session is DesktopDevSession & { pendingApproval: DesktopDevPendingApproval } {
  return Boolean(
    session &&
    session.status === "waiting-approval" &&
    session.pendingApproval &&
    typeof session.pendingApproval.approvalId === "string" &&
    session.pendingApproval.approvalId.trim().length > 0,
  );
}

export function canApprovePendingSession(
  session: DesktopDevSession | null | undefined,
  hasApprovePermission: boolean,
): boolean {
  return hasApprovePermission && isSessionWaitingApproval(session);
}

export function validateProjectDraft(draft: ProjectFormDraft): {
  valid: boolean;
  errors: ProjectFormErrors;
} {
  const errors: ProjectFormErrors = {};
  const name = draft.name.trim();
  if (!name) {
    errors.name = "请输入项目名称";
  } else if (name.length > 120 || name.includes("\0")) {
    errors.name = "项目名称长度不能超过 120 个字符";
  }

  const rootPath = draft.rootPath.trim();
  if (!rootPath) {
    errors.rootPath = "请输入宿主机 Git 仓库绝对路径";
  } else if (!rootPath.startsWith("/")) {
    errors.rootPath = "仓库路径必须为以 / 开头的宿主机绝对路径";
  } else if (rootPath === "/") {
    errors.rootPath = "禁止将系统根目录 / 登记为研发项目";
  } else if (rootPath.length > 1024 || /[\0\r\n]/.test(rootPath)) {
    errors.rootPath = "仓库路径格式无效或超过长度上限";
  } else if (rootPath.split("/").includes("..")) {
    errors.rootPath = "仓库路径不允许包含 .. 相对上级片段";
  }

  const model = draft.defaultModel.trim();
  if (model.length > 128 || model.includes("\0")) {
    errors.defaultModel = "默认模型名称不能超过 128 个字符";
  }

  const secretRef = draft.apiKeySecretReference.trim();
  if (secretRef.length > 512 || secretRef.includes("\0")) {
    errors.apiKeySecretReference = "密钥引用路径不能超过 512 个字符";
  }

  const gitAuthMode = draft.gitAuthMode ?? "default";
  if (gitAuthMode === "local-ssh-key") {
    const keyName = draft.gitSshKeyName.trim();
    if (!keyName) {
      errors.gitSshKeyName = "请选择本机 ~/.ssh 密钥名称";
    } else if (
      keyName.length > 128 ||
      keyName.includes("/") ||
      keyName.includes("\\") ||
      keyName.includes("..") ||
      keyName.includes("\0")
    ) {
      errors.gitSshKeyName = "SSH 密钥名称格式无效";
    }
  } else if (gitAuthMode === "secret-ssh-key" || gitAuthMode === "secret-https-token") {
    const gitSecret = draft.gitSecretReference.trim();
    if (!gitSecret) {
      errors.gitSecretReference = "请选择密钥库凭据引用";
    } else if (gitSecret.length > 512 || gitSecret.includes("\0")) {
      errors.gitSecretReference = "密钥库引用路径不能超过 512 个字符";
    }
  }

  return {
    valid: Object.keys(errors).length === 0,
    errors,
  };
}

function normalizeProjectGitAuthFields(draft: ProjectFormDraft): {
  gitAuthMode: ProjectFormDraft["gitAuthMode"];
  gitSshKeyName: string | null;
  gitSecretReference: string | null;
} {
  const gitAuthMode = draft.gitAuthMode ?? "default";
  const sshKey = draft.gitSshKeyName.trim();
  const gitSecret = draft.gitSecretReference.trim();
  return {
    gitAuthMode,
    gitSshKeyName: gitAuthMode === "local-ssh-key" && sshKey ? sshKey : null,
    gitSecretReference:
      (gitAuthMode === "secret-ssh-key" || gitAuthMode === "secret-https-token") && gitSecret
        ? gitSecret
        : null,
  };
}

export function buildCreateProjectPayload(draft: ProjectFormDraft): DesktopCreateDevProjectInput {
  const model = draft.defaultModel.trim();
  const secretRef = draft.apiKeySecretReference.trim();
  const gitAuth = normalizeProjectGitAuthFields(draft);
  return {
    name: draft.name.trim(),
    rootPath: draft.rootPath.trim(),
    defaultEngine: draft.defaultEngine,
    ...(draft.defaultEngine === "custom" ? { defaultApiMode: draft.defaultApiMode } : {}),
    defaultModel: model ? model : null,
    defaultEffort: draft.defaultEffort,
    defaultMode: draft.defaultMode,
    apiKeySecretReference: secretRef ? secretRef : null,
    ...gitAuth,
  };
}

export function buildUpdateProjectPayload(
  draft: ProjectFormDraft,
  version: number,
): DesktopUpdateDevProjectInput {
  const model = draft.defaultModel.trim();
  const secretRef = draft.apiKeySecretReference.trim();
  const gitAuth = normalizeProjectGitAuthFields(draft);
  return {
    name: draft.name.trim(),
    rootPath: draft.rootPath.trim(),
    defaultEngine: draft.defaultEngine,
    ...(draft.defaultEngine === "custom" ? { defaultApiMode: draft.defaultApiMode } : {}),
    defaultModel: model ? model : null,
    defaultEffort: draft.defaultEffort,
    defaultMode: draft.defaultMode,
    apiKeySecretReference: secretRef ? secretRef : null,
    ...gitAuth,
    version,
  };
}

export function validateWorkspaceDraft(draft: WorkspaceFormDraft): {
  valid: boolean;
  errors: WorkspaceFormErrors;
} {
  const errors: WorkspaceFormErrors = {};
  const branchName = draft.branchName.trim();
  if (!branchName) {
    errors.branchName = "请输入新建并行 Worktree 的分支名称";
  } else {
    const branchErr = validateGitBranchLike(branchName, "分支名称");
    if (branchErr) errors.branchName = branchErr;
  }

  const name = draft.name.trim();
  if (name.length > 120 || name.includes("\0")) {
    errors.name = "工作区显示名称不能超过 120 个字符";
  }

  const baseRef = draft.baseRef.trim();
  if (baseRef) {
    const baseErr = validateGitBranchLike(baseRef, "起始基准引用");
    if (baseErr) errors.baseRef = baseErr;
  }

  return {
    valid: Object.keys(errors).length === 0,
    errors,
  };
}

export function buildCreateWorkspacePayload(
  draft: WorkspaceFormDraft,
): DesktopCreateDevWorkspaceInput {
  const branchName = draft.branchName.trim();
  const name = draft.name.trim();
  const baseRef = draft.baseRef.trim();
  return {
    branchName,
    ...(name ? { name } : {}),
    ...(baseRef ? { baseRef } : {}),
  };
}

export function formatErrorMessage(error: unknown, fallback: string): string {
  if (error instanceof Error && error.message.trim()) {
    return error.message.trim();
  }
  return fallback;
}

export function isConflictError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const rec = error as { status?: unknown; code?: unknown };
  return (
    rec.status === 409 ||
    (typeof rec.code === "string" && rec.code.toLowerCase().includes("conflict"))
  );
}

export function isForbiddenError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const rec = error as { status?: unknown; code?: unknown };
  return rec.status === 403 || rec.code === "FORBIDDEN";
}

export {
  validateRemoteDraft,
  buildSaveRemotePayload,
  validateCommitInput,
  shortSha,
  formatRelativeOrShortTime,
  formatShortTime,
} from "@mistyberry/dev-editor/helpers/gitReview";
export {
  validateGitBranchLike,
  validateBranchCreateDraft,
  buildGitCheckoutCreatePayload,
} from "@mistyberry/dev-editor/helpers/gitReview";
export {
  validateSshKeyGenerateDraft,
  buildGenerateSshKeyPayload,
} from "@mistyberry/dev-editor/helpers/sshKeys";
