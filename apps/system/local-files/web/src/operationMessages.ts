import { createTranslator } from "@mistyberry/desktop-sdk";

const messages = {
  originalsSubmitted: {
    "zh-CN": "已提交原件变更，请在文件管理中查看结果。",
    "en-US": "Changes to the originals were submitted. Check the results in Files.",
  },
  originalsUnavailable: {
    "zh-CN": "无法核对原件。请关闭其他对话框并退出提权模式后重试。",
    "en-US": "Cannot review originals. Close other dialogs and exit Sudo mode, then try again.",
  },
  elevated: {
    "zh-CN": "已开启 MistyBerry File Sudo 管理员模式",
    "en-US": "MistyBerry File Sudo mode enabled",
  },
  dropped: {
    "zh-CN": "已退出 Sudo 管理员模式",
    "en-US": "Sudo mode disabled",
  },
  badBucket: {
    "zh-CN": "逻辑桶路径格式无效，请使用 bucket://<桶代码>",
    "en-US": "Invalid bucket path. Use bucket://<bucket-code>",
  },
  copied: {
    "zh-CN": "已复制分享链接（{0}）",
    "en-US": "Copied the sharing link for {0}",
  },
  compress: {
    "zh-CN": "已启动在线压缩任务",
    "en-US": "Started the archive job",
  },
  extract: {
    "zh-CN": "已启动在线解压任务",
    "en-US": "Started extraction",
  },
  uploaded: {
    "zh-CN": "已上传 {0} 个文件到逻辑桶",
    "en-US": "Uploaded {0} files to the bucket",
  },
  writeDenied: {
    "zh-CN": "当前逻辑桶没有上传写入权限",
    "en-US": "You cannot upload to this bucket",
  },
  cannotUpload: {
    "zh-CN": "当前目录不可写或缺少上传创建权限",
    "en-US": "The directory is read-only or you lack permission to upload",
  },
  dropDisabled: {
    "zh-CN": "当前视图或目录不支持拖拽上传",
    "en-US": "Drag-and-drop upload is unavailable in this view or directory",
  },
  reselect: {
    "zh-CN": "请重新选择原文件或文件夹继续上传",
    "en-US": "Select the original files or folder again to resume the upload",
  },
  directoryCreated: {
    "zh-CN": "目录已创建",
    "en-US": "Directory created",
  },
  folderCreated: {
    "zh-CN": "文件夹已创建",
    "en-US": "Folder created",
  },
  renamed: {
    "zh-CN": "已重命名",
    "en-US": "Renamed",
  },
  submitted: {
    "zh-CN": "已提交",
    "en-US": "Submitted",
  },
  checkJobs: {
    "zh-CN": "请在任务与下载查看",
    "en-US": "Check Tasks and Downloads",
  },
  deleted: {
    "zh-CN": "已删除 {0} 项",
    "en-US": "Deleted {0} items",
  },
  jobSubmitted: {
    "zh-CN": "已提交 {0} 项，请在任务与下载查看进度",
    "en-US": "Submitted {0} items. Track progress in Tasks and Downloads.",
  },
  affected: {
    "zh-CN": "已{0} {1} 项",
    "en-US": "{0}: {1} items",
  },
  complete: {
    "zh-CN": "{0}完成（共 {1} 个文件）",
    "en-US": "{0} complete ({1} files)",
  },
  cancelled: {
    "zh-CN": "{0}已取消",
    "en-US": "{0} cancelled",
  },
  direct: {
    "zh-CN": "已启动服务端直传作业（{0}）",
    "en-US": "Started server-side transfer ({0})",
  },
  fetch: {
    "zh-CN": "已启动服务端拉取作业（{0}）",
    "en-US": "Started server-side download ({0})",
  },
  crossBucket: {
    "zh-CN": "跨逻辑桶暂不支持直接剪切移动，请使用复制",
    "en-US": "Moving across buckets is unavailable. Use Copy.",
  },
  moved: {
    "zh-CN": "已移动 {0} 项",
    "en-US": "Moved {0} items",
  },
  sizeSaved: {
    "zh-CN": "目录大小统计完成并已写入 SQLite 索引",
    "en-US": "Calculated directory size and saved it to the SQLite index",
  },
  updated: {
    "zh-CN": "权限已更新（共 {0} 项）",
    "en-US": "Updated permissions for {0} items",
  },
  indexQueued: {
    "zh-CN": "已加入 SQLite 后台索引扫描队列",
    "en-US": "Queued the background SQLite index scan",
  },
  ignoreSaved: {
    "zh-CN": "已保存索引忽略规则",
    "en-US": "Saved index exclusion rules",
  },
  indexRemoved: {
    "zh-CN": "已移除索引目录",
    "en-US": "Removed directory from the index",
  },
  move: {
    "zh-CN": "移动",
    "en-US": "Move",
  },
  copy: {
    "zh-CN": "复制",
    "en-US": "Copy",
  },
  moveToBucket: {
    "zh-CN": "移动至逻辑桶",
    "en-US": "Move to bucket",
  },
  copyToBucket: {
    "zh-CN": "复制至逻辑桶",
    "en-US": "Copy to bucket",
  },
  moveFromBucket: {
    "zh-CN": "从逻辑桶移动至本机",
    "en-US": "Move from bucket to computer",
  },
  fetchFromBucket: {
    "zh-CN": "从逻辑桶拉取至本机",
    "en-US": "Download from bucket",
  },
  loadingWorkspace: {
    "zh-CN": "正在加载文件工作区…",
    "en-US": "Loading file workspace…",
  },
  loadingMounts: {
    "zh-CN": "正在刷新存储与挂载状态…",
    "en-US": "Refreshing storage and mounts…",
  },
  switchingSudoMode: {
    "zh-CN": "正在切换权限视图…",
    "en-US": "Switching privilege scope…",
  },
  bucketUnmounted: {
    "zh-CN": "已从侧栏取消挂载逻辑桶",
    "en-US": "Unmounted bucket from sidebar",
  },
  bucketMounted: {
    "zh-CN": "已挂载逻辑桶到侧栏",
    "en-US": "Mounted bucket to sidebar",
  },
  jobFailed: {
    "zh-CN": "{0}失败",
    "en-US": "{0} failed",
  },
  bucketCopiedFiles: {
    "zh-CN": "已复制 {0} 个文件",
    "en-US": "Copied {0} files",
  },
  bucketCopyFilesOnly: {
    "zh-CN": "逻辑桶复制仅支持文件对象",
    "en-US": "Bucket copy supports file objects only",
  },
  previewUnavailableTitle: {
    "zh-CN": "无法预览此文件",
    "en-US": "Unable to preview this file",
  },
  readContentFailed: {
    "zh-CN": "读取文件内容失败",
    "en-US": "Failed to read file content",
  },
  sudoPreviewFailed: {
    "zh-CN": "Sudo 提权预览失败",
    "en-US": "Failed to preview with Sudo elevation",
  },
  fileSaved: {
    "zh-CN": "已保存 {0}",
    "en-US": "Saved {0}",
  },
  saveFileFailed: {
    "zh-CN": "保存文件失败",
    "en-US": "Failed to save file",
  },
  saveConflict409: {
    "zh-CN": "保存失败：磁盘文件已被并发修改，请重新加载最新内容",
    "en-US": "Save conflict (409): File was modified on disk. Reload the latest content.",
  },
  reloadedLatestContent: {
    "zh-CN": "已重新加载磁盘最新文件内容",
    "en-US": "Reloaded latest content from disk",
  },
  reloadLatestFromDisk: {
    "zh-CN": "重新加载最新内容",
    "en-US": "Reload latest content",
  },
  previewTruncatedNote: {
    "zh-CN": "文件较大，仅预览前 1 MB 内容，在线编辑已禁用以保护原文件完整性。",
    "en-US":
      "Large file: showing the first 1 MB only. Online editing is disabled to preserve file integrity.",
  },
  jsonSyntaxErrorAt: {
    "zh-CN": "JSON 第 {0} 行 第 {1} 列语法错误：{2}",
    "en-US": "JSON syntax error at line {0}, column {1}: {2}",
  },
  jsonSyntaxError: {
    "zh-CN": "JSON 语法错误：{0}",
    "en-US": "JSON syntax error: {0}",
  },
  xmlSyntaxErrorAt: {
    "zh-CN": "XML 第 {0} 行语法错误：{1}",
    "en-US": "XML syntax error at line {0}: {1}",
  },
  xmlSyntaxError: {
    "zh-CN": "XML 语法错误：{0}",
    "en-US": "XML syntax error: {0}",
  },
  readArchiveFailed: {
    "zh-CN": "读取归档文件目录失败",
    "en-US": "Failed to read archive entries",
  },
  retryLoad: {
    "zh-CN": "重试",
    "en-US": "Retry",
  },
  archiveTruncatedNote: {
    "zh-CN": "归档条目较多，当前仅展示前 {0} 项预览（解压操作仍会完整处理全部条目）。",
    "en-US": "Showing the first {0} entries for preview. Extraction still processes all entries.",
  },
  mediaPreviewFailedTitle: {
    "zh-CN": "媒体流加载失败",
    "en-US": "Failed to load media stream",
  },
  reloadImage: {
    "zh-CN": "重新加载图片",
    "en-US": "Reload image",
  },
  retryMedia: {
    "zh-CN": "重试",
    "en-US": "Retry",
  },
  reconnectVideo: {
    "zh-CN": "重新连接视频流",
    "en-US": "Reconnect video stream",
  },
  trashLoadFailed: {
    "zh-CN": "读取回收站失败",
    "en-US": "Failed to load Trash",
  },
  trashSubmitFailed: {
    "zh-CN": "提交{0}任务失败",
    "en-US": "Failed to submit {0} job",
  },
  trashConfirmTitle: {
    "zh-CN": "确认回收站操作",
    "en-US": "Confirm Trash Action",
  },
  trashConfirmRestoreAll: {
    "zh-CN": "确定将回收站内全部 {0} 项还原到原位置吗？",
    "en-US": "Restore all {0} items in Trash to their original locations?",
  },
  trashConfirmEmptyAll: {
    "zh-CN": "确定清空回收站并永久删除全部 {0} 项吗？删除后无法还原。",
    "en-US": "Empty Trash and permanently delete all {0} items? This cannot be undone.",
  },
  trashConfirmPurgeSelected: {
    "zh-CN": "确定永久删除选中的 {0} 项吗？删除后无法还原。",
    "en-US": "Permanently delete {0} selected items? This cannot be undone.",
  },
  cancelAction: {
    "zh-CN": "取消",
    "en-US": "Cancel",
  },
  confirmRestoreAllBtn: {
    "zh-CN": "确认全部还原",
    "en-US": "Restore All",
  },
  confirmPurgeBtn: {
    "zh-CN": "确认永久删除",
    "en-US": "Delete Permanently",
  },
  confirmEmptyTrashBtn: {
    "zh-CN": "确认清空",
    "en-US": "Empty Trash",
  },
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}
