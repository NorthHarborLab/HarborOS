import { watch, type WatchSource } from "vue";
import { createTranslator, useAppFeedback } from "@mistyberry/desktop-sdk";

export const agentFeedback = useAppFeedback();

// 表单输入稳定后再报告校验结果，避免在用户键入时连续弹出提示。
export function useValidationFeedback(source: WatchSource<string | undefined>) {
  watch(
    source,
    (reason, _, cleanup) => {
      if (!reason) return;
      const timer = setTimeout(() => void agentFeedback.tip.warning(reason), 400);
      cleanup(() => clearTimeout(timer));
    },
    { immediate: true },
  );
}

export const tFeedback = createTranslator({
  terminalLoadFailed: {
    "zh-CN": "无法加载本地终端组件，请重试",
    "en-US": "Failed to load terminal component. Please retry.",
  },
  editApplied: {
    "zh-CN": "已应用编辑建议，尚未保存。Ctrl+Z 可撤销",
    "en-US": "Edit proposal applied (unsaved). Press Ctrl+Z to undo.",
  },
  taskNoticeOpenFailed: {
    "zh-CN": "无法打开任务通知",
    "en-US": "Failed to open task notification",
  },
  saveEditorFirst: {
    "zh-CN": "请先保存编辑器中的修改",
    "en-US": "Please save unsaved editor changes first",
  },
  branchSwitchConfirmFailed: {
    "zh-CN": "无法确认分支切换",
    "en-US": "Failed to confirm branch checkout",
  },
  gitSyncCompleted: {
    "zh-CN": "同步完成",
    "en-US": "Git sync completed",
  },
  gitBranchCompleted: {
    "zh-CN": "分支操作已完成",
    "en-US": "Branch operation completed",
  },
  selectionAddedToDraft: {
    "zh-CN": "选区已加入草稿，尚未发送",
    "en-US": "Selection added to draft (not sent yet)",
  },
  reviewAddedToDraft: {
    "zh-CN": "审阅意见已追加到草稿，尚未发送",
    "en-US": "Review notes appended to draft (not sent yet)",
  },
  checkpointChangedError: {
    "zh-CN": "检查点已变化，请刷新",
    "en-US": "Checkpoint changed. Please refresh.",
  },
  checkpointChangedFilesFailed: {
    "zh-CN": "无法获取变更文件",
    "en-US": "Failed to inspect changed files",
  },
  checkpointSaved: {
    "zh-CN": "已保存，工作树内容保持原样",
    "en-US": "Checkpoint saved. Working tree unchanged.",
  },
  checkpointRestored: {
    "zh-CN": "恢复成功。已选中恢复前副本，可核对后还原",
    "en-US": "Checkpoint restored. Pre-restore backup selected.",
  },
  checkpointDeleted: {
    "zh-CN": "已删除整组检查点",
    "en-US": "Checkpoint group deleted",
  },
  checkpointOperationFailed: {
    "zh-CN": "操作失败，请刷新并核对工作树",
    "en-US": "Operation failed. Refresh and verify the working tree.",
  },
  checkpointConflictSuffix: {
    "zh-CN": "{base}。请重新核对基线、文件状态和可用配额。",
    "en-US": "{base}. Re-verify baseline, file state, and quota.",
  },
  checkpointRestoreSuffix: {
    "zh-CN": "{base} 请刷新确认实际结果及恢复前副本。",
    "en-US": "{base} Refresh to confirm actual state and pre-restore backup.",
  },
  checkpointDirtyBlocked: {
    "zh-CN": "请先保存内嵌编辑器中未保存的修改，再重新核对磁盘版本。",
    "en-US": "Save unsaved embedded editor changes before verifying disk files.",
  },
  isolatedDiffPreviewFailed: {
    "zh-CN": "无法加载差异预览，请关闭后重试。",
    "en-US": "Failed to load diff preview. Close and retry.",
  },
  isolatedStoppedNotice: {
    "zh-CN": "已请求停止本次运行，后续结果将被丢弃。",
    "en-US": "Stop requested. Subsequent results will be discarded.",
  },
  isolatedWrittenNotice: {
    "zh-CN": "已写回 {path}",
    "en-US": "Written back to {path}",
  },
  isolatedDirtyAfterRun: {
    "zh-CN": "请先保存内嵌编辑器中的草稿，再核对磁盘版本。",
    "en-US": "Save embedded editor drafts before verifying disk versions.",
  },
  isolatedDirtyBeforeRun: {
    "zh-CN": "内嵌编辑器有未保存的修改。运行只使用已保存的磁盘版本。",
    "en-US": "Embedded editor has unsaved changes. Isolated runs use saved disk files only.",
  },
  isolatedForbidden: {
    "zh-CN": "当前账号没有执行此操作的权限，请重新核对授权。",
    "en-US": "Current account lacks permission for this action.",
  },
  isolatedConflict: {
    "zh-CN": "文件或运行配置已变化，请重新预览。",
    "en-US": "File or runtime configuration changed. Please preview again.",
  },
  isolatedTooLarge: {
    "zh-CN": "单个文件最大 64 KiB，合计最大 256 KiB。",
    "en-US": "Maximum 64 KiB per file and 256 KiB total.",
  },
  isolatedUnavailable: {
    "zh-CN": "当前工作区没有可用的隔离环境，请联系管理员检查配置。",
    "en-US": "No isolated runtime available for this workspace.",
  },
  isolatedInvalidInput: {
    "zh-CN": "请输入有效指令和 1 至 16 个不重复的相对路径。禁止隐藏文件、上级目录和凭据文件。",
    "en-US":
      "Enter a valid prompt and 1-16 unique relative paths without hidden or credential files.",
  },
  isolatedPreviewMismatch: {
    "zh-CN": "返回的文件清单或工作区不匹配，请重新预览。",
    "en-US": "Returned file manifest or workspace mismatched. Please preview again.",
  },
  isolatedPreviewFailed: {
    "zh-CN": "预览失败，请检查工作区、文件编码和配置。",
    "en-US": "Preview failed. Check workspace, file encoding, and configuration.",
  },
  isolatedResultMismatch: {
    "zh-CN": "结果与本次预览不匹配，已丢弃。",
    "en-US": "Result did not match preview and was discarded.",
  },
  isolatedRunFailed: {
    "zh-CN": "运行失败或超时，请核对隔离环境。请勿重复发送。",
    "en-US": "Isolated run failed or timed out. Verify environment before retrying.",
  },
  isolatedCancelUnconfirmed: {
    "zh-CN": "未能确认隔离进程已停止。已丢弃后续结果，请联系管理员核对。",
    "en-US": "Could not confirm isolated process stop. Results were discarded.",
  },
  isolatedDiskChanged: {
    "zh-CN": "磁盘原文或编辑状态已变化，未写回。请保存草稿并重新核对。",
    "en-US": "Disk content or editor state changed; not written back.",
  },
  isolatedWriteUnverified: {
    "zh-CN": "无法核实写回结果，请检查磁盘文件。",
    "en-US": "Could not verify writeback result. Check the file on disk.",
  },
  isolatedWriteFailed: {
    "zh-CN": "无法确认写回结果，请检查磁盘版本。",
    "en-US": "Failed to confirm writeback. Check disk version.",
  },
  recordingTooLarge: {
    "zh-CN": "录像超过 24 MiB，已丢弃。",
    "en-US": "Recording exceeded 24 MiB and was discarded.",
  },
  recordingFailed: {
    "zh-CN": "本机录像失败。",
    "en-US": "Local screen recording failed.",
  },
  recordingSaved: {
    "zh-CN": "录像已导出到本机。",
    "en-US": "Recording exported locally.",
  },
  recordingEmpty: {
    "zh-CN": "没有可保存的画面。",
    "en-US": "No frames available to save.",
  },
  recordingUnavailable: {
    "zh-CN": "当前环境无法录制画面。",
    "en-US": "Screen recording is unavailable in this environment.",
  },
  browserFillRejected: {
    "zh-CN": "请先点击普通文本框。密码和验证码输入框不可填写。",
    "en-US": "Click a standard text input first. Password and verification inputs are blocked.",
  },
  teamUnavailableError: {
    "zh-CN": "团队状态不可用，请回到原会话核对后再试",
    "en-US": "Team status unavailable. Check the original sessions and retry.",
  },
  teamDependencyError: {
    "zh-CN": "请先解除其他成员对此会话的依赖",
    "en-US": "Remove other members' dependencies on this session first.",
  },
  teamCleared: {
    "zh-CN": "已删除团队，原会话和工作树仍保留",
    "en-US": "Team deleted. Original sessions and worktrees were kept.",
  },
  teamDiscarded: {
    "zh-CN": "已恢复保存的名单",
    "en-US": "Restored saved team roster.",
  },
  teamUpdated: {
    "zh-CN": "团队已更新",
    "en-US": "Team updated.",
  },
  teamTurnAccepted: {
    "zh-CN": "已受理一轮。请刷新或打开会话核对进展。",
    "en-US": "One turn accepted. Refresh or open the session to check progress.",
  },
  teamUnavailableHint: {
    "zh-CN": "存在不可用的成员。请检查访问权限、会话归档和目标，或删除已保存的团队。",
    "en-US": "Some members are unavailable. Check permissions, archive state, or goals.",
  },
  teamOfflineCannotStart: {
    "zh-CN": "网络已断开，编排尚未开始。请在恢复联网后重新确认。",
    "en-US": "Network disconnected before orchestration started. Re-confirm when back online.",
  },
  teamAdvanceFailed: {
    "zh-CN": "{reason}。已停止续发，请核对会话与团队用量。",
    "en-US": "{reason}. Dispatch stopped; verify session and team usage.",
  },
  teamAdvanceFallback: {
    "zh-CN": "无法确认推进状态",
    "en-US": "Unable to confirm dispatch progress",
  },
  teamPauseWindowHint: {
    "zh-CN": "请先暂停当前窗口的自动推进",
    "en-US": "Pause automatic dispatch in the current window first",
  },
  teamInvalidTurnsHint: {
    "zh-CN": "请按剩余额度输入有效的整数轮次",
    "en-US": "Enter a valid integer turn count within the remaining quota",
  },
  maintenanceLoadFailed: {
    "zh-CN": "读取后台自动任务配置失败",
    "en-US": "Failed to load background maintenance settings",
  },
  maintenanceSaveFailed: {
    "zh-CN": "保存后台自动任务配置失败",
    "en-US": "Failed to save background maintenance settings",
  },
  maintenanceSaved: {
    "zh-CN": "AI 研发工作台后台自动任务配置已保存",
    "en-US": "Background maintenance settings saved",
  },
  mcpLoadFailed: {
    "zh-CN": "无法读取项目工具",
    "en-US": "Failed to load project MCP tools",
  },
  photosSearchFailed: {
    "zh-CN": "无法打开结果。请检查相册是否已启用，以及当前账号和 MistyBerry Agent 的检索权限。",
    "en-US": "Could not open results. Check that Photos is enabled and permissions are granted.",
  },
  workspaceTaskLoadFailed: {
    "zh-CN": "无法加载任务，请核对文件与权限",
    "en-US": "Failed to load task preview. Check files and permissions.",
  },
  workspaceEditLoadFailed: {
    "zh-CN": "无法加载差异，请核对文件与权限",
    "en-US": "Failed to load edit diff. Check files and permissions.",
  },
  debugPreviewFailed: {
    "zh-CN": "无法预览，请检查入口和读取权限",
    "en-US": "Failed to preview debug launch. Check entry file and read access.",
  },
  sourcePreviewFailed: {
    "zh-CN": "读取失败，请缩小范围或重新选择",
    "en-US": "Failed to load source preview. Narrow the line range or reselect.",
  },
  reviewSaveFailed: {
    "zh-CN": "未能确认保存结果，请核对已保存的审阅",
    "en-US": "Failed to confirm review save. Check saved reviews.",
  },
  questionsInvalid: {
    "zh-CN": "请核对回答",
    "en-US": "Please check your answers",
  },
  taskJoinFailed: {
    "zh-CN": "无法加入团队",
    "en-US": "Failed to join team",
  },
  taskListFailed: {
    "zh-CN": "读取任务失败，请刷新重试",
    "en-US": "Failed to load tasks. Refresh and retry.",
  },
  taskOpenFailed: {
    "zh-CN": "打开任务失败，请刷新重试",
    "en-US": "Failed to open task. Refresh and retry.",
  },
  inboxLoadFailed: {
    "zh-CN": "读取任务通知失败，请重试",
    "en-US": "Failed to load task notifications. Please retry.",
  },
  inboxActFailed: {
    "zh-CN": "任务通知操作失败，请刷新重试",
    "en-US": "Task notification action failed. Refresh and retry.",
  },
  treeLoadFailed: {
    "zh-CN": "无法读取工作区目录，请重试",
    "en-US": "Failed to read workspace directory. Please retry.",
  },
  forgeTargetsFailed: {
    "zh-CN": "无法获取托管仓库",
    "en-US": "Failed to load forge repositories",
  },
  forgeRecordsFailed: {
    "zh-CN": "读取托管记录失败，请检查授权",
    "en-US": "Failed to load forge records. Check credentials.",
  },
  forgeRefreshFailed: {
    "zh-CN": "无法刷新托管记录",
    "en-US": "Failed to refresh forge records",
  },
  forgeWriteFailed: {
    "zh-CN": "无法完成操作",
    "en-US": "Failed to complete forge operation",
  },
  forgePublished: {
    "zh-CN": "{kind} #{number} 已提交。平台状态更新可能延迟。",
    "en-US": "{kind} #{number} submitted. Platform status updates may be delayed.",
  },
  shareListFailed: {
    "zh-CN": "暂时无法读取分享，请刷新重试",
    "en-US": "Failed to load shares. Refresh and retry.",
  },
  shareCreated: {
    "zh-CN": "已分享给 {recipient}，到期时间 {expiry}",
    "en-US": "Shared with {recipient}, expires at {expiry}",
  },
  shareExcerptHidden: {
    "zh-CN": "已隐藏摘录，请重新打开以核对授权。",
    "en-US": "Excerpt hidden. Reopen to verify authorization.",
  },
  shareViewFailed: {
    "zh-CN": "摘录不可用，请刷新后重试",
    "en-US": "Excerpt unavailable. Refresh and retry.",
  },
  shareRevoked: {
    "zh-CN": "分享已撤销，对方无法再次打开。",
    "en-US": "Share revoked. The recipient can no longer open it.",
  },
  shareRevokeFailed: {
    "zh-CN": "未能确认撤销结果，请刷新核对",
    "en-US": "Could not confirm revocation. Refresh to verify.",
  },
  shareCreateFailed: {
    "zh-CN": "未能确认分享结果。重试将使用同一请求，也可以返回发件列表核对。",
    "en-US": "Could not confirm share creation. Retry or check Sent Shares.",
  },
  reviewListFailed: {
    "zh-CN": "无法读取审阅列表",
    "en-US": "Failed to load review list",
  },
  reviewHidden: {
    "zh-CN": "内容已隐藏，请重新打开讨论",
    "en-US": "Content hidden. Reopen the discussion.",
  },
  reviewRevoked: {
    "zh-CN": "邀请已撤销",
    "en-US": "Review invitation revoked",
  },
  reviewActFailed: {
    "zh-CN": "操作未确认，请重新打开讨论核对后再试",
    "en-US": "Action unconfirmed. Reopen the discussion to verify.",
  },
  containerForbidden: {
    "zh-CN": "没有查看容器的权限。",
    "en-US": "No permission to inspect development containers.",
  },
  containerConflict: {
    "zh-CN": "未找到匹配的运行实例。请检查工作树绑定、启动状态和用户。",
    "en-US": "No matching running container found. Check worktree binding and state.",
  },
  containerInspectFailed: {
    "zh-CN": "无法核对开发容器，请检查宿主连接后重试。",
    "en-US": "Failed to inspect development container. Check host connection.",
  },
  containerSudoDenied: {
    "zh-CN": "未获得短时提权，未连接容器。",
    "en-US": "Sudo elevation not granted; container not connected.",
  },
  memberAliasInvalid: {
    "zh-CN": "无法核对成员或操作，不能批准。",
    "en-US": "Cannot verify member or operation; approval disabled.",
  },
  selectReceiverFirst: {
    "zh-CN": "请先在对话栏选择可用的本机模型或自定义 AI。需要支持 Plan 且额度可用。",
    "en-US": "Select an available local model or custom AI with Plan support and quota first.",
  },
  editorLoadFailed: {
    "zh-CN": "无法加载本地编辑器",
    "en-US": "Failed to load embedded editor",
  },
  retryLabel: {
    "zh-CN": "重试",
    "en-US": "Retry",
  },
  recheckLabel: {
    "zh-CN": "重新核对",
    "en-US": "Re-verify",
  },
  reloadLabel: {
    "zh-CN": "重新加载",
    "en-US": "Reload",
  },
});
