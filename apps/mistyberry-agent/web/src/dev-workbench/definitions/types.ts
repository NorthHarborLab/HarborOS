export type ApiMode = "direct" | "assistant";
import type {
  DesktopAppIntent,
  DesktopDevEffortLevel,
  DesktopDevEngineInfo,
  DesktopDevEngineKind,
  DesktopDevEnginesResult,
  DesktopDevGitAuthMode,
  DesktopDevGitBranchItem,
  DesktopDevGitBranchList,
  DesktopDevGitCheckoutInput,
  DesktopDevGitCommitDetail,
  DesktopDevGitCommitItem,
  DesktopDevGitCommitResult,
  DesktopDevGitConnectionTestResult,
  DesktopDevGitDiff,
  DesktopDevGitFetchInput,
  DesktopDevGitFileStatus,
  DesktopDevGitLogResult,
  DesktopDevGitPullInput,
  DesktopDevGitPushInput,
  DesktopDevGitRemoteItem,
  DesktopDevGitRemoteList,
  DesktopDevGitStashApplyInput,
  DesktopDevGitStashDropInput,
  DesktopDevGitStashItem,
  DesktopDevGitStashList,
  DesktopDevGitStashPushInput,
  DesktopDevGitStatus,
  DesktopDevGitSyncOperation,
  DesktopDevGitSyncResult,
  DesktopDevPendingApproval,
  DesktopDevProject,
  DesktopDevSession,
  DesktopDevSessionDetail,
  DesktopDevSessionEvent,
  DesktopDevSessionEventKind,
  DesktopDevSessionMode,
  DesktopDevSessionStatus,
  DesktopDevSessionStreamEvent,
  DesktopDevSshKeyItem,
  DesktopDevSshKeyList,
  DesktopDevWorkspace,
  DesktopGenerateDevSshKeyInput,
  DesktopOpenParams,
  DesktopSaveDevGitRemoteInput,
} from "@mistyberry/desktop-sdk";

export type {
  DesktopAppIntent,
  DesktopDevEffortLevel,
  DesktopDevEngineInfo,
  DesktopDevEngineKind,
  DesktopDevEnginesResult,
  DesktopDevGitAuthMode,
  DesktopDevGitBranchItem,
  DesktopDevGitBranchList,
  DesktopDevGitCheckoutInput,
  DesktopDevGitCommitDetail,
  DesktopDevGitCommitItem,
  DesktopDevGitCommitResult,
  DesktopDevGitConnectionTestResult,
  DesktopDevGitDiff,
  DesktopDevGitFetchInput,
  DesktopDevGitFileStatus,
  DesktopDevGitLogResult,
  DesktopDevGitPullInput,
  DesktopDevGitPushInput,
  DesktopDevGitRemoteItem,
  DesktopDevGitRemoteList,
  DesktopDevGitStashApplyInput,
  DesktopDevGitStashDropInput,
  DesktopDevGitStashItem,
  DesktopDevGitStashList,
  DesktopDevGitStashPushInput,
  DesktopDevGitStatus,
  DesktopDevGitSyncOperation,
  DesktopDevGitSyncResult,
  DesktopDevPendingApproval,
  DesktopDevProject,
  DesktopDevSession,
  DesktopDevSessionDetail,
  DesktopDevSessionEvent,
  DesktopDevSessionEventKind,
  DesktopDevSessionMode,
  DesktopDevSessionStatus,
  DesktopDevSessionStreamEvent,
  DesktopDevSshKeyItem,
  DesktopDevSshKeyList,
  DesktopDevWorkspace,
  DesktopGenerateDevSshKeyInput,
  DesktopOpenParams,
  DesktopSaveDevGitRemoteInput,
};

export interface ProjectFormDraft {
  name: string;
  rootPath: string;
  defaultEngine: DesktopDevEngineKind;
  defaultApiMode?: ApiMode;
  defaultModel: string;
  defaultEffort: DesktopDevEffortLevel;
  defaultMode: DesktopDevSessionMode;
  apiKeySecretReference: string;
  gitAuthMode: DesktopDevGitAuthMode;
  gitSshKeyName: string;
  gitSecretReference: string;
}

export interface ProjectFormErrors {
  name?: string;
  rootPath?: string;
  defaultModel?: string;
  apiKeySecretReference?: string;
  gitSshKeyName?: string;
  gitSecretReference?: string;
}

export interface WorkspaceFormDraft {
  branchName: string;
  name: string;
  baseRef: string;
}

export interface WorkspaceFormErrors {
  branchName?: string;
  name?: string;
  baseRef?: string;
}

export interface ComposerParameters {
  apiMode?: ApiMode;
  serviceTier?: string;
  projectKey?: boolean;
  workspaceTools?: boolean;
  skipHistory?: boolean;
  engine: DesktopDevEngineKind;
  model: string;
  effort: DesktopDevEffortLevel;
  mode: DesktopDevSessionMode;
}

export interface DiscardConfirmTarget {
  mode: "single" | "all";
  path?: string;
  includeUntracked: boolean;
  title: string;
  description: string;
}

export interface CoalescedSessionBlock {
  output?: string;
  id: string;
  kind: DesktopDevSessionEventKind;
  startSequence: number;
  endSequence: number;
  content: string;
  toolName: string | null;
  approvalId: string | null;
  payload: Record<string, unknown> | null;
  createdAt: string;
  eventCount: number;
}

export interface InlineMarkdownSegment {
  kind: "text" | "code" | "bold";
  text: string;
}

export type MarkdownBlockToken =
  | {
      kind: "heading";
      level: 1 | 2 | 3;
      segments: InlineMarkdownSegment[];
    }
  | {
      kind: "paragraph";
      segments: InlineMarkdownSegment[];
    }
  | {
      kind: "list";
      ordered: boolean;
      items: InlineMarkdownSegment[][];
    }
  | {
      kind: "code";
      language: string;
      code: string;
    };

export type DiffLineKind = "meta" | "hunk" | "add" | "del" | "context";

export interface ParsedDiffLine {
  index: number;
  kind: DiffLineKind;
  oldLine: number | null;
  newLine: number | null;
  prefix: string;
  content: string;
  raw: string;
}

export interface ParsedDiffFile {
  header: string;
  oldPath: string | null;
  newPath: string | null;
  additions: number;
  deletions: number;
  lines: ParsedDiffLine[];
}

export interface ParsedUnifiedDiff {
  files: ParsedDiffFile[];
  lines: ParsedDiffLine[];
  additions: number;
  deletions: number;
  isEmpty: boolean;
}

export type {
  CommitRefBadge,
  CommitGraphLayout,
  CommitGraphSegment,
  CommitGraphRow,
} from "@mistyberry/dev-editor/helpers/commitGraph";

import type {
  SemanticTone,
  GitCollabTab,
  CategorizedGitFile,
  SelectedDiffTarget,
  RemoteFormDraft,
  RemoteFormErrors,
  GitFileSection,
} from "@mistyberry/dev-editor/helpers/gitReview";
export type {
  SemanticTone,
  GitCollabTab,
  CategorizedGitFile,
  SelectedDiffTarget,
  RemoteFormDraft,
  RemoteFormErrors,
  GitFileSection,
};
export type { BranchCreateDraft, BranchCreateErrors } from "@mistyberry/dev-editor/helpers/gitReview";
export type { SshKeyGenerateDraft, SshKeyGenerateErrors } from "@mistyberry/dev-editor/helpers/sshKeys";
