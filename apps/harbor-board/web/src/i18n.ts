import {
  createTranslator,
  desktopLocale,
  type DesktopEnumDictionaries,
  type DesktopEnumDictionary,
} from "@mistyberry/desktop-sdk";
import { computed, type ComputedRef } from "vue";
import type { EdgeKind, SectionColor, TaskPriority, TaskStatus } from "./types";

export const BOARD_MESSAGES = {
  sidebarAriaLabel: {
    "zh-CN": "个人白板工作空间导航",
    "en-US": "MistyBerry Board workspaces",
  },
  groupInbox: {
    "zh-CN": "默认空间",
    "en-US": "Inbox",
  },
  groupWorkspaces: {
    "zh-CN": "工作空间",
    "en-US": "Workspaces",
  },
  groupArchived: {
    "zh-CN": "已归档",
    "en-US": "Archived",
  },
  inboxBadge: {
    "zh-CN": "收件箱",
    "en-US": "Inbox",
  },
  newWorkspaceBtn: {
    "zh-CN": "新建空间",
    "en-US": "New Workspace",
  },
  newWorkspaceShort: {
    "zh-CN": "新建工作空间",
    "en-US": "Create workspace",
  },
  editWorkspaceBtn: {
    "zh-CN": "空间设置",
    "en-US": "Workspace settings",
  },
  showArchivedSwitch: {
    "zh-CN": "显示已归档",
    "en-US": "Show archived",
  },
  loadingBoard: {
    "zh-CN": "正在同步白板工作空间…",
    "en-US": "Syncing whiteboard workspace…",
  },
  workingBusy: {
    "zh-CN": "保存中…",
    "en-US": "Saving…",
  },
  saveAction: {
    "zh-CN": "保存",
    "en-US": "Save",
  },
  createAction: {
    "zh-CN": "创建",
    "en-US": "Create",
  },
  cancelAction: {
    "zh-CN": "取消",
    "en-US": "Cancel",
  },
  deleteAction: {
    "zh-CN": "删除",
    "en-US": "Delete",
  },
  editAction: {
    "zh-CN": "编辑",
    "en-US": "Edit",
  },
  closeAction: {
    "zh-CN": "关闭",
    "en-US": "Close",
  },
  refreshAction: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  copyAction: {
    "zh-CN": "复制",
    "en-US": "Copy",
  },
  copiedTip: {
    "zh-CN": "已复制到剪贴板",
    "en-US": "Copied to clipboard",
  },
  copyFailedTip: {
    "zh-CN": "当前环境不支持写入系统剪贴板，请手动复制",
    "en-US": "System clipboard unavailable in this context; please copy manually",
  },
  // Views & Toolbar
  viewWhiteboard: {
    "zh-CN": "白板视图",
    "en-US": "Whiteboard",
  },
  viewList: {
    "zh-CN": "列表视图",
    "en-US": "List",
  },
  viewSwitcherAria: {
    "zh-CN": "切换白板或列表视图",
    "en-US": "Switch between whiteboard and list views",
  },
  searchPlaceholder: {
    "zh-CN": "检索任务标题、标签或描述…",
    "en-US": "Filter tasks by title, tag, or description…",
  },
  filterAllStatus: {
    "zh-CN": "全部状态",
    "en-US": "All Statuses",
  },
  filterAllPriority: {
    "zh-CN": "全部优先级",
    "en-US": "All Priorities",
  },
  filterOverdueOnly: {
    "zh-CN": "仅逾期",
    "en-US": "Overdue",
  },
  zoomOut: {
    "zh-CN": "缩小画布",
    "en-US": "Zoom out",
  },
  zoomReset: {
    "zh-CN": "重置缩放至 100%",
    "en-US": "Reset zoom to 100%",
  },
  zoomIn: {
    "zh-CN": "放大画布",
    "en-US": "Zoom in",
  },
  fitCanvas: {
    "zh-CN": "适应画布",
    "en-US": "Fit",
  },
  fitCanvasAria: {
    "zh-CN": "缩放并平移以完整显示全部泳道和卡片",
    "en-US": "Fit all swimlanes and cards into view",
  },
  linkModeBtn: {
    "zh-CN": "连线",
    "en-US": "Link",
  },
  linkModeActiveHint: {
    "zh-CN": "连线模式：点击源任务再点击目标任务（Esc 退出）",
    "en-US": "Link mode: click source task then target task (Esc to exit)",
  },
  linkSourcePickedHint: {
    "zh-CN": "已选起点「{title}」，请点击目标任务卡片",
    "en-US": 'Source "{title}" selected — click target task card',
  },
  addSectionBtn: {
    "zh-CN": "泳道",
    "en-US": "Section",
  },
  addSectionAria: {
    "zh-CN": "新建状态泳道或自由分组",
    "en-US": "Add status swimlane or freeform section",
  },
  addNoteBtn: {
    "zh-CN": "便签",
    "en-US": "Note",
  },
  addNoteAria: {
    "zh-CN": "在白板添加思维便签",
    "en-US": "Add sticky note to whiteboard",
  },
  addTaskBtn: {
    "zh-CN": "新建任务",
    "en-US": "New Task",
  },
  // Status & Priority labels
  statusTodo: {
    "zh-CN": "待办",
    "en-US": "Todo",
  },
  statusInProgress: {
    "zh-CN": "进行中",
    "en-US": "In Progress",
  },
  statusBlocked: {
    "zh-CN": "已阻塞",
    "en-US": "Blocked",
  },
  statusDone: {
    "zh-CN": "已完成",
    "en-US": "Done",
  },
  statusCancelled: {
    "zh-CN": "已取消",
    "en-US": "Cancelled",
  },
  statusUnbound: {
    "zh-CN": "自由分组",
    "en-US": "Freeform",
  },
  priorityLow: {
    "zh-CN": "低优",
    "en-US": "Low",
  },
  priorityMedium: {
    "zh-CN": "常规",
    "en-US": "Medium",
  },
  priorityHigh: {
    "zh-CN": "高优",
    "en-US": "High",
  },
  priorityUrgent: {
    "zh-CN": "紧急",
    "en-US": "Urgent",
  },
  workspaceActive: {
    "zh-CN": "活跃",
    "en-US": "Active",
  },
  workspaceArchived: {
    "zh-CN": "已归档",
    "en-US": "Archived",
  },
  edgeDependsOn: {
    "zh-CN": "前置依赖",
    "en-US": "Depends on",
  },
  edgeRelatesTo: {
    "zh-CN": "关联参考",
    "en-US": "Relates to",
  },
  colorNeutral: {
    "zh-CN": "中性灰",
    "en-US": "Neutral",
  },
  colorAccent: {
    "zh-CN": "主题蓝",
    "en-US": "Accent",
  },
  colorWarning: {
    "zh-CN": "琥珀黄",
    "en-US": "Warning",
  },
  colorSuccess: {
    "zh-CN": "翠竹绿",
    "en-US": "Success",
  },
  colorDanger: {
    "zh-CN": "警示红",
    "en-US": "Danger",
  },
  colorInfo: {
    "zh-CN": "晴空青",
    "en-US": "Info",
  },
  enumUnavailable: {
    "zh-CN": "未知",
    "en-US": "Unknown",
  },
  // Whiteboard Canvas, Swimlanes & Drag-to-Status
  canvasAriaLabel: {
    "zh-CN": "个人白板无限画布，支持自由拖拽泳道及跨泳道磁吸调整任务顺序",
    "en-US": "Interactive whiteboard canvas with free-draggable swimlanes and magnetic task docking",
  },
  sectionTaskCount: {
    "zh-CN": "{count} 项",
    "en-US": "{count} tasks",
  },
  sectionAddTaskTitle: {
    "zh-CN": "在此泳道新建任务",
    "en-US": "Add task in this swimlane",
  },
  sectionEditTitle: {
    "zh-CN": "编辑泳道属性",
    "en-US": "Edit swimlane",
  },
  sectionResizeTitle: {
    "zh-CN": "拖拽调整泳道尺寸",
    "en-US": "Drag to resize swimlane",
  },
  dragTransitionPreview: {
    "zh-CN": "松手流转 → {status}",
    "en-US": "Drop → {status}",
  },
  dragMoveIntoSection: {
    "zh-CN": "松手归入「{name}」",
    "en-US": 'Drop into "{name}"',
  },
  dragSnapHere: {
    "zh-CN": "松手吸附至此",
    "en-US": "Release to snap here",
  },
  dragSnapBackOrigin: {
    "zh-CN": "超出泳道范围 · 松手回弹原位",
    "en-US": "Outside swimlanes · Release to snap back",
  },
  emptySwimlaneHint: {
    "zh-CN": "暂无任务 · 拖入卡片或点击 + 新建",
    "en-US": "No tasks · Drop a card or click + to add",
  },
  statusAutoTransitionTip: {
    "zh-CN": "任务已移入「{section}」并自动流转为「{status}」",
    "en-US": 'Moved to "{section}" and transitioned status to {status}',
  },
  taskQuickToggleAria: {
    "zh-CN": "切换任务完成状态：{title}",
    "en-US": "Toggle task completion: {title}",
  },
  taskPortTitle: {
    "zh-CN": "拖拽至此建立任务依赖或关联连线",
    "en-US": "Drag from port onto another task to create link",
  },
  taskMcpBadgeTitle: {
    "zh-CN": "由受控 AI 主脑经静态 MCP 创建或更新（{actor}）",
    "en-US": "Created or updated via controlled static MCP ({actor})",
  },
  taskOverdueLabel: {
    "zh-CN": "已逾期 · {time}",
    "en-US": "Overdue · {time}",
  },
  taskDueLabel: {
    "zh-CN": "截止 {time}",
    "en-US": "Due {time}",
  },
  taskStartLabel: {
    "zh-CN": "开始 {time}",
    "en-US": "Start {time}",
  },
  taskReminderSetTitle: {
    "zh-CN": "已设提醒：{time}",
    "en-US": "Reminder scheduled: {time}",
  },
  taskCoverAlt: {
    "zh-CN": "{title} 封面附图",
    "en-US": "Cover image for {title}",
  },
  edgeDeleteTitle: {
    "zh-CN": "移除此任务连线",
    "en-US": "Remove task link",
  },
  notePlaceholder: {
    "zh-CN": "记录灵感、约束或留给 MistyBerry Mind 的上下文备忘…",
    "en-US": "Write brainstorming notes or semantic context for MistyBerry Mind…",
  },
  noteEditTitle: {
    "zh-CN": "编辑便签",
    "en-US": "Edit sticky note",
  },
  noteDeleteTitle: {
    "zh-CN": "删除便签",
    "en-US": "Delete sticky note",
  },
  noteDefaultText: {
    "zh-CN": "新便签：补充阶段目标或主脑归档提示",
    "en-US": "New sticky note: capture context or Mind routing cues",
  },
  emptyBoardTitle: {
    "zh-CN": "当前白板暂无匹配任务",
    "en-US": "No Matching Tasks on Board",
  },
  emptyBoardDesc: {
    "zh-CN": "点击右上角「新建任务」或直接在任意状态泳道内创建卡片，亦可由 MistyBerry Mind 自动归档。",
    "en-US":
      "Click New Task in the toolbar or add cards inside any status swimlane. MistyBerry Mind can also route tasks here.",
  },
  // List View
  colStatus: {
    "zh-CN": "状态",
    "en-US": "Status",
  },
  colTitle: {
    "zh-CN": "任务标题与标签",
    "en-US": "Task & Tags",
  },
  colSwimlane: {
    "zh-CN": "所属泳道",
    "en-US": "Swimlane",
  },
  colPriority: {
    "zh-CN": "优先级",
    "en-US": "Priority",
  },
  colChecklist: {
    "zh-CN": "子清单",
    "en-US": "Checklist",
  },
  colImages: {
    "zh-CN": "附图",
    "en-US": "Images",
  },
  colSchedule: {
    "zh-CN": "排期与耗时",
    "en-US": "Schedule & Effort",
  },
  colActions: {
    "zh-CN": "操作",
    "en-US": "Actions",
  },
  unassignedLane: {
    "zh-CN": "未归入泳道",
    "en-US": "Unassigned",
  },
  actionFocusCanvas: {
    "zh-CN": "定位白板",
    "en-US": "Locate",
  },
  listSummaryCount: {
    "zh-CN": "显示 {visible} / 共 {total} 项任务",
    "en-US": "Showing {visible} of {total} tasks",
  },
  // Task Modal
  taskModalCreateTitle: {
    "zh-CN": "新建白板任务",
    "en-US": "Create Whiteboard Task",
  },
  taskModalEditTitle: {
    "zh-CN": "任务详情与编辑",
    "en-US": "Task Details & Editor",
  },
  fieldTaskTitle: {
    "zh-CN": "任务标题",
    "en-US": "Task Title",
  },
  fieldTaskTitlePlaceholder: {
    "zh-CN": "输入清晰可执行的目标，例如：接入静态 MCP 白板检索工具",
    "en-US": "Enter an actionable task title…",
  },
  fieldTaskStatus: {
    "zh-CN": "当前状态",
    "en-US": "Status",
  },
  fieldTaskPriority: {
    "zh-CN": "优先级",
    "en-US": "Priority",
  },
  fieldTaskSection: {
    "zh-CN": "所属状态泳道 / 分组",
    "en-US": "Swimlane / Section",
  },
  fieldTaskDescription: {
    "zh-CN": "详细描述（支持多行 Markdown）",
    "en-US": "Description (Multiline Markdown)",
  },
  fieldTaskDescriptionPlaceholder: {
    "zh-CN": "记录上下文背景、验收标准、代码路径或参考要点…",
    "en-US": "Document context, acceptance criteria, file paths, or notes…",
  },
  fieldTaskTags: {
    "zh-CN": "标签（逗号分隔）",
    "en-US": "Tags (comma-separated)",
  },
  fieldTaskTagsPlaceholder: {
    "zh-CN": "例如：kernel, fluent-ui, urgent",
    "en-US": "e.g., kernel, fluent-ui, release",
  },
  sectionTimeHeading: {
    "zh-CN": "时间排期与提醒（时区：{tz}）",
    "en-US": "Schedule & Reminder (Time zone: {tz})",
  },
  fieldStartAt: {
    "zh-CN": "计划开始时间",
    "en-US": "Planned Start",
  },
  fieldDueAt: {
    "zh-CN": "截止时间",
    "en-US": "Due Time",
  },
  fieldRemindAt: {
    "zh-CN": "桌面提醒时间",
    "en-US": "Reminder Time",
  },
  fieldEstimatedMinutes: {
    "zh-CN": "预计耗时（分钟）",
    "en-US": "Estimated Duration (min)",
  },
  fieldCompletedAt: {
    "zh-CN": "实际完成时间",
    "en-US": "Completed At",
  },
  notCompletedYet: {
    "zh-CN": "尚未完成",
    "en-US": "Not completed",
  },
  clearTimeBtn: {
    "zh-CN": "清除",
    "en-US": "Clear",
  },
  sectionImagesHeading: {
    "zh-CN": "图片附件（{count}/12 · 支持拖拽或 Ctrl+V 粘贴截图）",
    "en-US": "Image Attachments ({count}/12 · Drag & Drop or Ctrl+V Paste)",
  },
  imageDropzonePrompt: {
    "zh-CN": "点击选择图片、拖拽文件至此，或直接按 Ctrl+V 粘贴剪贴板截图",
    "en-US": "Click to choose images, drag files here, or press Ctrl+V to paste screenshot",
  },
  imageDropzoneSub: {
    "zh-CN": "仅限 PNG / JPEG / WebP / GIF 真实光栅图像，单张 ≤ 8 MiB（自动校验文件魔数）",
    "en-US": "PNG / JPEG / WebP / GIF up to 8 MiB each (magic-byte verified)",
  },
  selectImageBtn: {
    "zh-CN": "上传图片",
    "en-US": "Upload Image",
  },
  uploadingImageText: {
    "zh-CN": "正在上传图片…",
    "en-US": "Uploading image…",
  },
  pendingUploadBadge: {
    "zh-CN": "待创建后上传",
    "en-US": "Queued on create",
  },
  previewImageTitle: {
    "zh-CN": "查看原图大图",
    "en-US": "View full-size image",
  },
  deleteImageTitle: {
    "zh-CN": "删除此附图",
    "en-US": "Delete attachment",
  },
  lightboxDialogAria: {
    "zh-CN": "任务附图原图预览",
    "en-US": "Full-size task image preview",
  },
  sectionChecklistHeading: {
    "zh-CN": "执行检查清单（{done}/{total}）",
    "en-US": "Checklist ({done}/{total})",
  },
  checklistInputPlaceholder: {
    "zh-CN": "输入子步骤并按回车添加…",
    "en-US": "Add checklist item and press Enter…",
  },
  addChecklistItemBtn: {
    "zh-CN": "添加步骤",
    "en-US": "Add Item",
  },
  removeChecklistItemAria: {
    "zh-CN": "移除检查项",
    "en-US": "Remove checklist item",
  },
  sectionDependenciesHeading: {
    "zh-CN": "依赖与关联连线",
    "en-US": "Dependencies & Task Links",
  },
  depTargetPlaceholder: {
    "zh-CN": "选择同一工作空间内的其他任务…",
    "en-US": "Select another task in this workspace…",
  },
  addDependencyBtn: {
    "zh-CN": "建立连线",
    "en-US": "Add Link",
  },
  depOutgoingPrefix: {
    "zh-CN": "指向 →",
    "en-US": "To →",
  },
  depIncomingPrefix: {
    "zh-CN": "来自 ←",
    "en-US": "From ←",
  },
  noDependenciesHint: {
    "zh-CN": "暂无关联任务。可在此添加或在白板画布拖拽卡片右侧连线端口。",
    "en-US": "No task links yet. Add one here or drag a card's right port on the whiteboard.",
  },
  sectionContextHeading: {
    "zh-CN": "关联工程路径与外部链接",
    "en-US": "Linked Path & External URL",
  },
  fieldLinkedPath: {
    "zh-CN": "关联仓库/文件路径",
    "en-US": "Linked File / Repo Path",
  },
  fieldLinkedPathPlaceholder: {
    "zh-CN": "例如：/srv/workspace/MistyBerry/kernel/MistyBerry.Kernel",
    "en-US": "e.g., /srv/workspace/MistyBerry/kernel",
  },
  fieldLinkedUrl: {
    "zh-CN": "关联参考网址（HTTP/HTTPS）",
    "en-US": "Linked Reference URL (HTTP/HTTPS)",
  },
  fieldLinkedUrlPlaceholder: {
    "zh-CN": "例如：https://example.com/spec/42",
    "en-US": "e.g., https://example.com/spec/42",
  },
  // Swimlane Modal
  sectionModalCreateTitle: {
    "zh-CN": "新建白板泳道 / 分组",
    "en-US": "Create Swimlane / Section",
  },
  sectionModalEditTitle: {
    "zh-CN": "编辑白板泳道",
    "en-US": "Edit Swimlane",
  },
  fieldSectionName: {
    "zh-CN": "泳道名称",
    "en-US": "Swimlane Name",
  },
  fieldSectionNamePlaceholder: {
    "zh-CN": "例如：待评审 / Code Review",
    "en-US": "e.g., Code Review / QA",
  },
  fieldSectionBoundStatus: {
    "zh-CN": "绑定自动流转状态",
    "en-US": "Bound Task Status",
  },
  sectionBoundStatusHelp: {
    "zh-CN": "绑定状态后，将任务卡片拖入此泳道会自动更新任务状态及完成时间。",
    "en-US": "Dragging a task card into a status-bound swimlane automatically updates its status.",
  },
  fieldSectionColor: {
    "zh-CN": "泳道语义配色",
    "en-US": "Accent Tone",
  },
  fieldSectionWidth: {
    "zh-CN": "宽度（px）",
    "en-US": "Width (px)",
  },
  fieldSectionHeight: {
    "zh-CN": "最小高度（px）",
    "en-US": "Min Height (px)",
  },
  cannotDeleteLastSectionHint: {
    "zh-CN": "工作空间至少需保留一条泳道，无法删除最后一条泳道",
    "en-US": "At least one swimlane is required in a workspace",
  },
  // Workspace Modal
  workspaceModalCreateTitle: {
    "zh-CN": "新建个人白板工作空间",
    "en-US": "Create Whiteboard Workspace",
  },
  workspaceModalEditTitle: {
    "zh-CN": "工作空间设置与主脑语义描述",
    "en-US": "Workspace Settings & Mind Routing",
  },
  fieldWorkspaceName: {
    "zh-CN": "工作空间名称",
    "en-US": "Workspace Name",
  },
  fieldWorkspaceNamePlaceholder: {
    "zh-CN": "例如：MistyBerry 内核研发 / 家庭服务器运维",
    "en-US": "e.g., MistyBerry Kernel R&D / Homelab Ops",
  },
  fieldWorkspaceDescription: {
    "zh-CN": "主脑语义匹配描述（MistyBerry Mind 自动归类依据）",
    "en-US": "Semantic Description (Used by MistyBerry Mind for Auto-Matching)",
  },
  fieldWorkspaceDescriptionPlaceholder: {
    "zh-CN": "说明此空间负责的项目主题、关键词与适用范围，MistyBerry Mind 会结合描述和标签自动匹配最佳白板空间…",
    "en-US":
      "Describe the topics, projects, and scope of this workspace so MistyBerry Mind can match tasks automatically using description and tags…",
  },
  workspaceSemanticHint: {
    "zh-CN": "MistyBerry Mind 在通过 MCP 归档新任务时，会优先按工作空间名称、语义描述、标签与关联路径打分匹配。",
    "en-US":
      "MistyBerry Mind scores workspace name, semantic description, tags, and linked path when routing tasks via MCP.",
  },
  fieldWorkspaceTags: {
    "zh-CN": "语义标签（逗号分隔）",
    "en-US": "Semantic Tags (comma-separated)",
  },
  fieldWorkspaceTagsPlaceholder: {
    "zh-CN": "例如：dotnet, aot, security, release",
    "en-US": "e.g., dotnet, aot, security, release",
  },
  fieldWorkspaceSeedLanes: {
    "zh-CN": "自动创建 4 条标准状态泳道（待办 / 进行中 / 已阻塞 / 已完成）",
    "en-US": "Create 4 default status swimlanes (Todo / In Progress / Blocked / Done)",
  },
  fieldWorkspaceArchived: {
    "zh-CN": "归档此工作空间（默认从日常匹配中隐藏）",
    "en-US": "Archive this workspace (hide from active matching by default)",
  },
  // Sticky Note Modal
  noteModalTitle: {
    "zh-CN": "编辑白板便签",
    "en-US": "Edit Sticky Note",
  },
  fieldNoteText: {
    "zh-CN": "便签内容",
    "en-US": "Note Text",
  },
  fieldNoteColor: {
    "zh-CN": "便签配色",
    "en-US": "Note Tone",
  },
  // Desktop Widget
  widgetTitle: {
    "zh-CN": "个人白板焦点",
    "en-US": "Board Focus",
  },
  widgetOpenApp: {
    "zh-CN": "打开白板",
    "en-US": "Open Board",
  },
  widgetMetricTodo: {
    "zh-CN": "待办",
    "en-US": "Todo",
  },
  widgetMetricInProgress: {
    "zh-CN": "进行中",
    "en-US": "Active",
  },
  widgetMetricOverdue: {
    "zh-CN": "已逾期",
    "en-US": "Overdue",
  },
  widgetEmptyFocus: {
    "zh-CN": "今日任务均已就绪，点击打开白板规划新事项",
    "en-US": "All caught up! Open MistyBerry Board to plan next steps.",
  },
  widgetLoading: {
    "zh-CN": "正在同步待办摘要…",
    "en-US": "Loading focus tasks…",
  },
  widgetRetry: {
    "zh-CN": "读取失败 · 点击重试",
    "en-US": "Load failed · Retry",
  },
  // Feedback tips, validations & confirmations
  errTitleRequired: {
    "zh-CN": "请输入任务标题",
    "en-US": "Please enter a task title",
  },
  errWorkspaceNameRequired: {
    "zh-CN": "请输入工作空间名称",
    "en-US": "Please enter a workspace name",
  },
  errSectionNameRequired: {
    "zh-CN": "请输入泳道名称",
    "en-US": "Please enter a swimlane name",
  },
  errInvalidLinkedUrl: {
    "zh-CN": "关联网址须为合法的 http:// 或 https:// 绝对地址",
    "en-US": "Linked URL must be a valid absolute http:// or https:// URL",
  },
  errImageEmpty: {
    "zh-CN": "所选图片文件为空",
    "en-US": "Selected image file is empty",
  },
  errImageTooLarge: {
    "zh-CN": "图片「{name}」超过 8 MiB 上限",
    "en-US": 'Image "{name}" exceeds the 8 MiB limit',
  },
  errImageInvalidFormat: {
    "zh-CN": "图片「{name}」格式不受支持（仅限 PNG / JPEG / WebP / GIF 真实图片）",
    "en-US": 'Unsupported image format for "{name}" (PNG / JPEG / WebP / GIF only)',
  },
  errImageCountLimit: {
    "zh-CN": "单个任务最多支持添加 12 张附图",
    "en-US": "Each task supports at most 12 attached images",
  },
  errEdgeSelfLoop: {
    "zh-CN": "不能在同一个任务自身之间建立连线",
    "en-US": "Cannot link a task to itself",
  },
  tipTaskCreated: {
    "zh-CN": "任务卡片已创建",
    "en-US": "Task card created",
  },
  tipTaskSaved: {
    "zh-CN": "任务更新已保存",
    "en-US": "Task changes saved",
  },
  tipTaskDeleted: {
    "zh-CN": "任务已删除",
    "en-US": "Task deleted",
  },
  tipImageUploaded: {
    "zh-CN": "附图「{name}」已上传",
    "en-US": 'Attached image "{name}"',
  },
  tipImageDeleted: {
    "zh-CN": "附图已移除",
    "en-US": "Image attachment removed",
  },
  tipSectionSaved: {
    "zh-CN": "泳道已保存",
    "en-US": "Swimlane saved",
  },
  tipSectionDeleted: {
    "zh-CN": "泳道已删除，原有任务已自动归入其余泳道",
    "en-US": "Swimlane deleted; tasks moved into remaining swimlanes",
  },
  tipWorkspaceCreated: {
    "zh-CN": "工作空间「{name}」已创建",
    "en-US": 'Workspace "{name}" created',
  },
  tipWorkspaceSaved: {
    "zh-CN": "工作空间设置已更新",
    "en-US": "Workspace settings updated",
  },
  tipWorkspaceDeleted: {
    "zh-CN": "工作空间已删除",
    "en-US": "Workspace deleted",
  },
  tipNoteCreated: {
    "zh-CN": "已在画布添加便签",
    "en-US": "Sticky note added to canvas",
  },
  tipNoteDeleted: {
    "zh-CN": "便签已删除",
    "en-US": "Sticky note deleted",
  },
  tipEdgeCreated: {
    "zh-CN": "任务连线已建立",
    "en-US": "Task link created",
  },
  tipEdgeDeleted: {
    "zh-CN": "任务连线已移除",
    "en-US": "Task link removed",
  },
  tipRevisionReloaded: {
    "zh-CN": "检测到主脑或其他窗口刚更新了白板，已自动同步最新快照",
    "en-US": "Board was updated concurrently; synced latest snapshot",
  },
  confirmDeleteTaskTitle: {
    "zh-CN": "删除白板任务",
    "en-US": "Delete Task",
  },
  confirmDeleteTaskBody: {
    "zh-CN": "确认永久删除任务「{title}」及其关联附图吗？该操作不可撤销。",
    "en-US": 'Permanently delete task "{title}" and its attached images? This cannot be undone.',
  },
  confirmDeleteSectionTitle: {
    "zh-CN": "删除白板泳道",
    "en-US": "Delete Swimlane",
  },
  confirmDeleteSectionBody: {
    "zh-CN": "确认删除泳道「{name}」？泳道内的任务卡片不会丢失，将自动吸附至其余状态泳道。",
    "en-US":
      'Delete swimlane "{name}"? Tasks inside will automatically dock into remaining swimlanes.',
  },
  confirmDeleteWorkspaceTitle: {
    "zh-CN": "删除工作空间",
    "en-US": "Delete Workspace",
  },
  confirmDeleteWorkspaceBody: {
    "zh-CN": "确认永久删除工作空间「{name}」及其中的全部泳道、任务、便签与附图？此操作不可恢复。",
    "en-US":
      'Permanently delete workspace "{name}" and all of its swimlanes, tasks, notes, and images? This cannot be undone.',
  },
  loadBoardFailed: {
    "zh-CN": "读取白板数据失败",
    "en-US": "Failed to load whiteboard data",
  },
  saveBoardFailed: {
    "zh-CN": "保存白板变更失败",
    "en-US": "Failed to save whiteboard changes",
  },
} as const;

export const t = createTranslator(BOARD_MESSAGES);

export function getTaskStatusLabel(status: TaskStatus): string {
  switch (status) {
    case "todo":
      return t("statusTodo");
    case "in_progress":
      return t("statusInProgress");
    case "blocked":
      return t("statusBlocked");
    case "done":
      return t("statusDone");
    case "cancelled":
      return t("statusCancelled");
  }
}

export function getTaskPriorityLabel(priority: TaskPriority): string {
  switch (priority) {
    case "low":
      return t("priorityLow");
    case "medium":
      return t("priorityMedium");
    case "high":
      return t("priorityHigh");
    case "urgent":
      return t("priorityUrgent");
  }
}

export function getSectionColorLabel(color: SectionColor): string {
  switch (color) {
    case "neutral":
      return t("colorNeutral");
    case "accent":
      return t("colorAccent");
    case "warning":
      return t("colorWarning");
    case "success":
      return t("colorSuccess");
    case "danger":
      return t("colorDanger");
    case "info":
      return t("colorInfo");
  }
}

export function getEdgeKindLabel(kind: EdgeKind): string {
  return kind === "depends_on" ? t("edgeDependsOn") : t("edgeRelatesTo");
}

function makeDictionary(
  key: string,
  version: string,
  items: DesktopEnumDictionary["items"],
): DesktopEnumDictionary {
  return { key, name: key, version, items };
}

export function createBoardEnumDictionaries(): ComputedRef<DesktopEnumDictionaries> {
  return computed(() => {
    const version = desktopLocale.value;
    const statusMap: Record<string, DesktopEnumDictionary> = {
      "board.taskStatus": makeDictionary("board.taskStatus", version, [
        { value: "todo", label: t("statusTodo"), color: "neutral" },
        { value: "in_progress", label: t("statusInProgress"), color: "primary" },
        { value: "blocked", label: t("statusBlocked"), color: "warning" },
        { value: "done", label: t("statusDone"), color: "success" },
        { value: "cancelled", label: t("statusCancelled"), color: "neutral" },
      ]),
      "board.sectionBoundStatus": makeDictionary("board.sectionBoundStatus", version, [
        { value: "unbound", label: t("statusUnbound"), color: "neutral" },
        { value: "todo", label: t("statusTodo"), color: "neutral" },
        { value: "in_progress", label: t("statusInProgress"), color: "primary" },
        { value: "blocked", label: t("statusBlocked"), color: "warning" },
        { value: "done", label: t("statusDone"), color: "success" },
        { value: "cancelled", label: t("statusCancelled"), color: "neutral" },
      ]),
      "board.taskPriority": makeDictionary("board.taskPriority", version, [
        { value: "low", label: t("priorityLow"), color: "neutral" },
        { value: "medium", label: t("priorityMedium"), color: "info" },
        { value: "high", label: t("priorityHigh"), color: "warning" },
        { value: "urgent", label: t("priorityUrgent"), color: "danger" },
      ]),
      "board.workspaceStatus": makeDictionary("board.workspaceStatus", version, [
        { value: "active", label: t("workspaceActive"), color: "success" },
        { value: "archived", label: t("workspaceArchived"), color: "neutral" },
      ]),
      "board.edgeKind": makeDictionary("board.edgeKind", version, [
        { value: "depends_on", label: t("edgeDependsOn"), color: "warning" },
        { value: "relates_to", label: t("edgeRelatesTo"), color: "info" },
      ]),
    };

    return {
      async get(name: string): Promise<DesktopEnumDictionary> {
        return statusMap[name] ?? makeDictionary(name, version, []);
      },
    };
  });
}
