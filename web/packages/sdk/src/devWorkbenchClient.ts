import type {
  DesktopDevSessionStreamEvent,
  DesktopDevWorkbench,
  DesktopDevWorkbenchMethod,
  DesktopEventName,
} from "@desktop/contracts";

const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

export interface DesktopDevWorkbenchClient extends DesktopDevWorkbench {
  onSessionStream(listener: (event: DesktopDevSessionStreamEvent) => void): () => void;
}

export function createDevWorkbenchClient(
  call: <T>(method: DesktopDevWorkbenchMethod, params: object, timeoutMs?: number) => Promise<T>,
  subscribe?: <T>(event: DesktopEventName, listener: (value: T) => void) => () => void,
): DesktopDevWorkbenchClient {
  return {
    engines: (options) =>
      call(
        "devWorkbench.engines",
        options?.refresh !== undefined ? { refresh: options.refresh } : {},
      ),
    maintenanceSettings: () => call("devWorkbench.maintenanceSettings", {}),
    updateMaintenanceSettings: (input) =>
      call("devWorkbench.updateMaintenanceSettings", { input: defined({ ...input }) }),
    listWorkflows: (sessionId) => call("devWorkbench.listWorkflows", { sessionId }),
    previewWorkflow: (sessionId, name) => call("devWorkbench.previewWorkflow", { sessionId, name }),
    runWorkflowStep: (sessionId, input) =>
      call("devWorkbench.runWorkflowStep", { sessionId, input }, 65_000),
    changeExtension: (workspaceId, engine, kind, name, enabled, reviewId) =>
      call(
        "devWorkbench.changeExtension",
        { workspaceId, engine, kind, name, enabled, reviewId },
        105_000,
      ),
    extensionLifecycle: (workspaceId, engine, kind, name, operation, reviewId) =>
      call(
        "devWorkbench.extensionLifecycle",
        { workspaceId, engine, kind, name, operation, reviewId },
        150_000,
      ),
    extensions: (workspaceId, engine, kind) =>
      call("devWorkbench.extensions", { workspaceId, engine, kind }, 65_000),
    mcpTools: (workspaceId) => call("devWorkbench.mcpTools", { workspaceId }),
    approveDocument: (sessionId, approvalId, document) =>
      call("devWorkbench.approveDocument", { sessionId, approvalId, document }, 90000),
    approveKnowledge: (sessionId, approvalId, knowledge) =>
      call("devWorkbench.approveKnowledge", { sessionId, approvalId, knowledge }, 90000),
    approveMcp: (sessionId, approvalId) =>
      call("devWorkbench.approveMcp", { sessionId, approvalId }, 90000),
    discoverEngine: (workspaceId, engine, options) =>
      call(
        "devWorkbench.discoverEngine",
        options?.refresh !== undefined
          ? { workspaceId, engine, refresh: options.refresh }
          : { workspaceId, engine },
        65_000,
      ),
    projects: () => call("devWorkbench.projects", {}),
    createProject: (input) => call("devWorkbench.createProject", { input: defined({ ...input }) }),
    updateProject: (id, input) =>
      call("devWorkbench.updateProject", { id, input: defined({ ...input }) }),
    deleteProject: (id) => call("devWorkbench.deleteProject", { id }),
    previewIsolatedAgent: (workspaceId, input) =>
      call("devWorkbench.previewIsolatedAgent", { workspaceId, input }, 30_000),
    runIsolatedAgent: (workspaceId, input, revision) =>
      call("devWorkbench.runIsolatedAgent", { workspaceId, input, revision }, 160_000),
    cancelIsolatedAgent: (workspaceId, runId) =>
      call("devWorkbench.cancelIsolatedAgent", { workspaceId, runId }, 30_000),
    workspaceContainer: (projectId, workspaceId, expectedRoot) =>
      call("devWorkbench.workspaceContainer", { projectId, workspaceId, expectedRoot }, 65_000),
    containerTerminal: (projectId, workspaceId, expectedRoot, revision, cols, rows) =>
      call(
        "devWorkbench.containerTerminal",
        { projectId, workspaceId, expectedRoot, revision, cols, rows },
        150_000,
      ),
    workspaceTerminal: (projectId, workspaceId, expectedRoot, cols, rows) =>
      call(
        "devWorkbench.workspaceTerminal",
        { projectId, workspaceId, expectedRoot, cols, rows },
        30000,
      ),
    workspaces: (projectId) => call("devWorkbench.workspaces", { projectId }),
    createWorkspace: (projectId, input) =>
      call("devWorkbench.createWorkspace", { projectId, input: defined({ ...input }) }, 30_000),
    deleteWorkspace: (workspaceId) => call("devWorkbench.deleteWorkspace", { workspaceId }, 30_000),
    gitStatus: (workspaceId) => call("devWorkbench.gitStatus", { workspaceId }),
    gitDiff: (workspaceId, query) =>
      call(
        "devWorkbench.gitDiff",
        query === undefined ? { workspaceId } : { workspaceId, query: defined({ ...query }) },
      ),
    gitStage: (workspaceId, input) =>
      call("devWorkbench.gitStage", { workspaceId, input: defined({ ...input }) }),
    gitDiscard: (workspaceId, input) =>
      call("devWorkbench.gitDiscard", { workspaceId, input: defined({ ...input }) }),
    gitCommit: (workspaceId, input) =>
      call("devWorkbench.gitCommit", { workspaceId, input: defined({ ...input }) }, 30_000),
    draftGitCommitMessage: (workspaceId, input) =>
      call(
        "devWorkbench.draftGitCommitMessage",
        { workspaceId, input: defined({ ...input }) },
        95_000,
      ),
    listSshKeys: () => call("devWorkbench.listSshKeys", {}),
    generateSshKey: (input) =>
      call("devWorkbench.generateSshKey", { input: defined({ ...input }) }, 30_000),
    gitLog: (workspaceId, limit) =>
      call("devWorkbench.gitLog", limit === undefined ? { workspaceId } : { workspaceId, limit }),
    gitCommitDetail: (workspaceId, commitHash) =>
      call("devWorkbench.gitCommitDetail", { workspaceId, commitHash }),
    gitCompare: (workspaceId, baseRef, targetRef, limit) =>
      call(
        "devWorkbench.gitCompare",
        limit === undefined
          ? { workspaceId, baseRef, targetRef }
          : { workspaceId, baseRef, targetRef, limit },
        30_000,
      ),
    gitBranches: (workspaceId) => call("devWorkbench.gitBranches", { workspaceId }),
    gitCheckout: (workspaceId, input) =>
      call("devWorkbench.gitCheckout", { workspaceId, input: defined({ ...input }) }, 30_000),
    gitDeleteBranch: (workspaceId, input) =>
      call("devWorkbench.gitDeleteBranch", { workspaceId, input: defined({ ...input }) }, 60_000),
    gitRenameBranch: (workspaceId, input) =>
      call("devWorkbench.gitRenameBranch", { workspaceId, input: defined({ ...input }) }, 30_000),
    gitMergeBranch: (workspaceId, input) =>
      call("devWorkbench.gitMergeBranch", { workspaceId, input: defined({ ...input }) }, 60_000),
    gitRebaseBranch: (workspaceId, input) =>
      call("devWorkbench.gitRebaseBranch", { workspaceId, input: defined({ ...input }) }, 60_000),
    gitCherryPick: (workspaceId, input) =>
      call("devWorkbench.gitCherryPick", { workspaceId, input: defined({ ...input }) }, 60_000),
    gitRemotes: (projectId) => call("devWorkbench.gitRemotes", { projectId }),
    gitSaveRemote: (projectId, input) =>
      call("devWorkbench.gitSaveRemote", { projectId, input: defined({ ...input }) }),
    gitRemoveRemote: (projectId, remoteName) =>
      call("devWorkbench.gitRemoveRemote", { projectId, remoteName }),
    testGitConnection: (projectId, input) =>
      call(
        "devWorkbench.testGitConnection",
        input === undefined ? { projectId } : { projectId, input: defined({ ...input }) },
        30_000,
      ),
    gitFetch: (workspaceId, input) =>
      call(
        "devWorkbench.gitFetch",
        input === undefined ? { workspaceId } : { workspaceId, input: defined({ ...input }) },
        60_000,
      ),
    gitPull: (workspaceId, input) =>
      call(
        "devWorkbench.gitPull",
        input === undefined ? { workspaceId } : { workspaceId, input: defined({ ...input }) },
        60_000,
      ),
    gitPush: (workspaceId, input) =>
      call(
        "devWorkbench.gitPush",
        input === undefined ? { workspaceId } : { workspaceId, input: defined({ ...input }) },
        60_000,
      ),
    gitCheckpoints: (workspaceId) => call("devWorkbench.gitCheckpoints", { workspaceId }),
    createCheckpoint: (workspaceId, label, paths) =>
      call("devWorkbench.createCheckpoint", { workspaceId, label, paths }, 60000),
    previewCheckpoint: (workspaceId, id) =>
      call("devWorkbench.previewCheckpoint", { workspaceId, id }, 30000),
    restoreCheckpoint: (workspaceId, id, revision, scope) =>
      call("devWorkbench.restoreCheckpoint", { workspaceId, id, revision, scope }, 60000),
    deleteCheckpoint: (workspaceId, groupId) =>
      call("devWorkbench.deleteCheckpoint", { workspaceId, groupId }),
    gitStashes: (workspaceId) => call("devWorkbench.gitStashes", { workspaceId }),
    gitStashPush: (workspaceId, input) =>
      call(
        "devWorkbench.gitStashPush",
        input === undefined ? { workspaceId } : { workspaceId, input: defined({ ...input }) },
        30_000,
      ),
    gitStashApply: (workspaceId, input) =>
      call("devWorkbench.gitStashApply", { workspaceId, input: defined({ ...input }) }, 30_000),
    gitStashDrop: (workspaceId, input) =>
      call("devWorkbench.gitStashDrop", { workspaceId, input: defined({ ...input }) }),
    sessions: (workspaceId) => call("devWorkbench.sessions", { workspaceId }),
    createSession: (workspaceId, input) =>
      call(
        "devWorkbench.createSession",
        input === undefined ? { workspaceId } : { workspaceId, input: defined({ ...input }) },
        30_000,
      ),
    organizeSession: (sessionId, change) =>
      call("devWorkbench.organizeSession", { sessionId, change }),
    searchMessages: (workspaceId, query, beforeSessionId) =>
      call("devWorkbench.searchMessages", { workspaceId, query, beforeSessionId }, 60000),
    listAttachments: (workspaceId) => call("devWorkbench.listAttachments", { workspaceId }, 60000),
    beginAttachment: (workspaceId, input) =>
      call("devWorkbench.beginAttachment", { workspaceId, input }, 60000),
    uploadAttachmentPart: (workspaceId, attachmentId, index, content) =>
      call(
        "devWorkbench.uploadAttachmentPart",
        { workspaceId, attachmentId, index, content },
        60000,
      ),
    completeAttachment: (workspaceId, attachmentId) =>
      call("devWorkbench.completeAttachment", { workspaceId, attachmentId }, 60000),
    downloadAttachmentPart: (workspaceId, attachmentId, index) =>
      call("devWorkbench.downloadAttachmentPart", { workspaceId, attachmentId, index }, 60000),
    cancelAttachment: (workspaceId, attachmentId) =>
      call("devWorkbench.cancelAttachment", { workspaceId, attachmentId }, 60000),
    inspectAttachment: (workspaceId, attachmentId) =>
      call("devWorkbench.inspectAttachment", { workspaceId, attachmentId }, 60000),
    previewAttachment: (workspaceId, target) =>
      call("devWorkbench.previewAttachment", { workspaceId, target }, 60000),
    createReview: (input) =>
      call("devWorkbench.createReview", { input: defined({ ...input }) }, 30000),
    listReviews: (direction, query) =>
      call("devWorkbench.listReviews", { direction, query: defined({ ...query }) }, 30000),
    reviewThread: (direction, reviewId, input) =>
      call(
        "devWorkbench.reviewThread",
        { direction, reviewId, input: defined({ ...input }) },
        30000,
      ),
    createShare: (input) => call("devWorkbench.createShare", { input }, 30000),
    listShares: (direction, beforeShareId) =>
      call("devWorkbench.listShares", { direction, beforeShareId }, 30000),
    viewShare: (direction, shareId) =>
      call("devWorkbench.viewShare", { direction, shareId }, 30000),
    revokeShare: (shareId) => call("devWorkbench.revokeShare", { shareId }, 30000),
    previewQuote: (workspaceId, target) =>
      call("devWorkbench.previewQuote", { workspaceId, target }, 30000),
    sourceCandidates: (workspaceId, query, changedOnly) =>
      call("devWorkbench.sourceCandidates", { workspaceId, query, changedOnly }, 30000),
    inspectWorkspaceFile: (workspaceId, path, openRevision) =>
      call("devWorkbench.inspectWorkspaceFile", { workspaceId, path, openRevision }, 60000),
    downloadWorkspacePart: (workspaceId, path, index, sha256) =>
      call("devWorkbench.downloadWorkspacePart", { workspaceId, path, index, sha256 }, 60000),
    previewSource: (workspaceId, target) =>
      call("devWorkbench.previewSource", { workspaceId, target }, 30000),
    nativeHistory: (workspaceId, engine, cursor) =>
      call("devWorkbench.nativeHistory", { workspaceId, engine, cursor }, 60_000),
    previewHistory: (workspaceId, engine, input) =>
      call("devWorkbench.previewHistory", { workspaceId, engine, input }, 60_000),
    connectHistory: (workspaceId, engine, input) =>
      call("devWorkbench.connectHistory", { workspaceId, engine, input }, 90_000),
    compactSession: (sessionId, clientRequestId, expectedSequence) =>
      call("devWorkbench.compactSession", { sessionId, clientRequestId, expectedSequence }, 60_000),
    sessionDetail: (sessionId) => call("devWorkbench.sessionDetail", { sessionId }),
    handoffSession: (sessionId, input) =>
      call("devWorkbench.handoffSession", { sessionId, input }, 120000),
    sendTurn: (sessionId, input) =>
      call("devWorkbench.sendTurn", { sessionId, input: defined({ ...input }) }, 60_000),
    mergeTeam: (projectId, command) => call("devWorkbench.mergeTeam", { projectId, command }),
    projectTeam: (projectId, command) => call("devWorkbench.projectTeam", { projectId, command }),
    taskCenter: (query) => call("devWorkbench.taskCenter", { query }),
    sessionGoal: (sessionId, command) => call("devWorkbench.sessionGoal", { sessionId, command }),
    advanceGoal: (
      sessionId,
      clientRequestId,
      goalRevision,
      expectedSequence,
      automatic,
      teamRevision,
    ) =>
      call(
        "devWorkbench.advanceGoal",
        {
          sessionId,
          clientRequestId,
          goalRevision,
          expectedSequence,
          automatic,
          ...(teamRevision === undefined ? {} : { teamRevision }),
        },
        120_000,
      ),
    turnQueue: (sessionId, command) =>
      call("devWorkbench.turnQueue", { sessionId, command }, 30_000),
    dispatchQueuedTurn: (sessionId, clientRequestId, queueRevision, expectedSequence) =>
      call(
        "devWorkbench.dispatchQueuedTurn",
        { sessionId, clientRequestId, queueRevision, expectedSequence },
        60_000,
      ),
    answerInput: (sessionId, inputId, answers) =>
      call("devWorkbench.answerInput", { sessionId, inputId, answers }, 30_000),
    steerTurn: (sessionId, turnId, clientRequestId, prompt) =>
      call("devWorkbench.steerTurn", { sessionId, turnId, clientRequestId, prompt }, 30_000),
    interruptSession: (sessionId) => call("devWorkbench.interruptSession", { sessionId }),
    previewTask: (sessionId, approvalId) =>
      call("devWorkbench.previewTask", { sessionId, approvalId }, 30000),
    previewEdit: (sessionId, approvalId) =>
      call("devWorkbench.previewEdit", { sessionId, approvalId }, 30000),
    forge: (workspaceId, query) => call("devWorkbench.forge", { workspaceId, query }),
    writeForge: (workspaceId, command) => call("devWorkbench.writeForge", { workspaceId, command }),
    projectKnowledge: (workspaceId, projectId, command) =>
      call("devWorkbench.projectKnowledge", { workspaceId, projectId, command }),
    liveSessionBrowser: (sessionId, workspaceId, approvalId, command) =>
      call(
        "devWorkbench.liveSessionBrowser",
        { sessionId, workspaceId, approvalId, command },
        35000,
      ),
    liveBrowser: (workspaceId, clientRequestId, command) =>
      call("devWorkbench.liveBrowser", { workspaceId, clientRequestId, command }, 35000),
    runBrowser: (workspaceId, clientRequestId, plan) =>
      call("devWorkbench.runBrowser", { workspaceId, clientRequestId, plan }, 90000),
    approveBrowser: (sessionId, approvalId, plan) =>
      call("devWorkbench.approveBrowser", { sessionId, approvalId, plan }, 90000),
    approveAction: (sessionId, approvalId, approved, reason, editRevision, task) =>
      call(
        "devWorkbench.approveAction",
        defined({ sessionId, approvalId, approved, reason, editRevision, task }),
      ),
    sessionEvents: (sessionId, afterSeq) =>
      call(
        "devWorkbench.sessionEvents",
        afterSeq === undefined ? { sessionId } : { sessionId, afterSeq },
      ),
    streamSession: (sessionId, afterSeq, streamId) =>
      call("devWorkbench.streamSession", defined({ sessionId, afterSeq, streamId }), 30_000),
    stopSessionStream: (streamId) => call("devWorkbench.stopSessionStream", { streamId }),
    onSessionStream: (listener) =>
      subscribe ? subscribe("dev-session-stream", listener) : () => {},
  };
}
