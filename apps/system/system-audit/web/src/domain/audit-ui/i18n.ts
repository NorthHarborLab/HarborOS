import { createTranslator, desktopLocale } from "@mistyberry/desktop-sdk";

export { desktopLocale };

export const t = createTranslator({
  "nav.ariaLabel": {
    "zh-CN": "系统审计导航栏",
    "en-US": "System Audit navigation",
  },
  "tabs.analyticsLabel": {
    "zh-CN": "统计图表",
    "en-US": "Analytics",
  },
  "tabs.analyticsDesc": {
    "zh-CN": "按时间趋势、结果分类、来源服务与高频操作可视化分析审计态势",
    "en-US": "Analyze audit trends, outcomes, source services, and top operations visually",
  },
  "tabs.personLabel": {
    "zh-CN": "人员审计",
    "en-US": "User Audit",
  },
  "tabs.personDesc": {
    "zh-CN": "检索人员登录、授权与业务操作审计记录",
    "en-US": "Search user sign-in, authorization, and business operation audit events",
  },
  "tabs.systemLabel": {
    "zh-CN": "系统操作审计",
    "en-US": "System Audit",
  },
  "tabs.systemDesc": {
    "zh-CN": "检索服务间调用、后台任务与系统自动操作审计记录",
    "en-US": "Search inter-service calls, background tasks, and automated system operations",
  },
  "tabs.settingsLabel": {
    "zh-CN": "审计配置",
    "en-US": "Audit Settings",
  },
  "tabs.settingsDesc": {
    "zh-CN": "管理审计保留期限、导出行数上限、自动清理与日分区调度计划",
    "en-US": "Manage retention periods, export row limits, auto-cleanup, and daily partitions",
  },
  "loading.connecting": {
    "zh-CN": "正在加载审计权限与状态…",
    "en-US": "Loading audit permissions and status…",
  },
  "empty.settingsDenied": {
    "zh-CN": "没有审计配置访问权限",
    "en-US": "No permission to access Audit Settings",
  },
  "empty.systemDenied": {
    "zh-CN": "没有系统操作审计查看权限",
    "en-US": "No permission to view System Audit",
  },
  "empty.personDenied": {
    "zh-CN": "没有人员审计查看权限",
    "en-US": "No permission to view User Audit",
  },
  "empty.deniedDesc": {
    "zh-CN": "请联系系统管理员为当前账号授予相应的审计查询或配置权限。",
    "en-US": "Contact an administrator to grant audit query or configuration permissions.",
  },
  "empty.noKindRead": {
    "zh-CN": "没有{title}查看权限",
    "en-US": "No permission to view {title}",
  },
  "toolbar.subviewAria": {
    "zh-CN": "审计数据视图",
    "en-US": "Audit data view",
  },
  "toolbar.records": {
    "zh-CN": "审计记录",
    "en-US": "Audit Records",
  },
  "toolbar.exports": {
    "zh-CN": "本次导出 ({count})",
    "en-US": "Session Exports ({count})",
  },
  "toolbar.exportsAria": {
    "zh-CN": "本次导出",
    "en-US": "Session exports",
  },
  "common.refresh": {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  "common.filter": {
    "zh-CN": "筛选",
    "en-US": "Filter",
  },
  "common.clearFilter": {
    "zh-CN": "清空筛选",
    "en-US": "Clear Filters",
  },
  "common.save": {
    "zh-CN": "保存",
    "en-US": "Save",
  },
  "common.cancel": {
    "zh-CN": "取消",
    "en-US": "Cancel",
  },
  "common.close": {
    "zh-CN": "关闭",
    "en-US": "Close",
  },
  "common.query": {
    "zh-CN": "查询",
    "en-US": "Apply",
  },
  "common.unauthorized": {
    "zh-CN": "无权查看",
    "en-US": "Restricted",
  },
  "common.unavailable": {
    "zh-CN": "不可查看",
    "en-US": "Restricted",
  },
  "common.rowActions": {
    "zh-CN": "行操作",
    "en-US": "Row actions",
  },
  "api.fallbackError": {
    "zh-CN": "操作未完成，请稍后重试",
    "en-US": "Operation could not be completed. Please try again later.",
  },
  "api.conflict409": {
    "zh-CN": "{message}。授权或范围已变化，请按当前权限重新生成导出",
    "en-US": "{message}. Permissions or scope changed; regenerate the export with current grants.",
  },
  "api.expired410": {
    "zh-CN": "{message}。导出已过期，请重新生成",
    "en-US": "{message}. Export has expired; please regenerate it.",
  },
  "mgmt.readRevoked": {
    "zh-CN": "当前审计查看权限已撤销",
    "en-US": "Audit read permission was revoked",
  },
  "mgmt.exportRevoked": {
    "zh-CN": "当前审计导出权限已撤销",
    "en-US": "Audit export permission was revoked",
  },
  "mgmt.exportCreated": {
    "zh-CN": "导出任务已提交，可在任务列表查看进度",
    "en-US": "Export task submitted. Track progress in the export list.",
  },
  "mgmt.exportPublished": {
    "zh-CN": "导出已发布，可在有效期内下载",
    "en-US": "Export published and ready for download before expiration.",
  },
  "mgmt.downloadStarted": {
    "zh-CN": "下载已开始",
    "en-US": "Download started",
  },
  "events.exportTableTitle": {
    "zh-CN": "{title}导出任务",
    "en-US": "{title} Export Tasks",
  },
  "events.taskProgress": {
    "zh-CN": "导出进度：{progress}%（任务 {id}）",
    "en-US": "Export progress: {progress}% (Task {id})",
  },
  "events.selectAndExport": {
    "zh-CN": "选择字段并导出",
    "en-US": "Select Fields & Export",
  },
  "events.newExport": {
    "zh-CN": "新建导出",
    "en-US": "New Export",
  },
  "events.viewDetail": {
    "zh-CN": "查看详情",
    "en-US": "Details",
  },
  "events.publish": {
    "zh-CN": "发布",
    "en-US": "Publish",
  },
  "events.download": {
    "zh-CN": "下载",
    "en-US": "Download",
  },
  "events.fromLabel": {
    "zh-CN": "开始时间（北京时间）",
    "en-US": "Start Time (UTC+8)",
  },
  "events.toLabel": {
    "zh-CN": "结束时间（北京时间）",
    "en-US": "End Time (UTC+8)",
  },
  "category.authorization": {
    "zh-CN": "授权",
    "en-US": "Authorization",
  },
  "category.login": {
    "zh-CN": "登录",
    "en-US": "Sign-in",
  },
  "category.operation": {
    "zh-CN": "操作",
    "en-US": "Operation",
  },
  "category.sensitive": {
    "zh-CN": "敏感操作",
    "en-US": "Sensitive",
  },
  "outcome.Denied": {
    "zh-CN": "已拒绝",
    "en-US": "Denied",
  },
  "outcome.Failed": {
    "zh-CN": "失败",
    "en-US": "Failed",
  },
  "outcome.Succeeded": {
    "zh-CN": "成功",
    "en-US": "Succeeded",
  },
  "chart.deniedShort": {
    "zh-CN": "拒绝",
    "en-US": "Denied",
  },
  "chart.totalEvents": {
    "zh-CN": "总事件",
    "en-US": "Total Events",
  },
  "field.actorId": {
    "zh-CN": "操作人 ID",
    "en-US": "Actor ID",
  },
  "field.actorName": {
    "zh-CN": "操作人",
    "en-US": "Actor",
  },
  "field.authorizationDecisionId": {
    "zh-CN": "授权决策 ID",
    "en-US": "Decision ID",
  },
  "field.category": {
    "zh-CN": "类别",
    "en-US": "Category",
  },
  "field.changedFields": {
    "zh-CN": "变更字段",
    "en-US": "Changed Fields",
  },
  "field.correlationId": {
    "zh-CN": "关联 ID",
    "en-US": "Correlation ID",
  },
  "field.errorCode": {
    "zh-CN": "错误代码",
    "en-US": "Error Code",
  },
  "field.eventId": {
    "zh-CN": "事件 ID",
    "en-US": "Event ID",
  },
  "field.initiator": {
    "zh-CN": "发起方",
    "en-US": "Initiator",
  },
  "field.occurredAtUtc": {
    "zh-CN": "发生时间",
    "en-US": "Occurred At",
  },
  "field.operation": {
    "zh-CN": "操作",
    "en-US": "Operation",
  },
  "field.outcome": {
    "zh-CN": "结果",
    "en-US": "Outcome",
  },
  "field.reason": {
    "zh-CN": "原因",
    "en-US": "Reason",
  },
  "field.receivedAtUtc": {
    "zh-CN": "接收时间",
    "en-US": "Received At",
  },
  "field.sourceService": {
    "zh-CN": "来源服务",
    "en-US": "Source Service",
  },
  "field.targetId": {
    "zh-CN": "目标 ID",
    "en-US": "Target ID",
  },
  "field.targetResource": {
    "zh-CN": "目标资源",
    "en-US": "Target Resource",
  },
  "col.actorOrSource": {
    "zh-CN": "操作人 / 来源",
    "en-US": "Actor / Source",
  },
  "col.categoryOrOp": {
    "zh-CN": "类别 / 操作",
    "en-US": "Category / Operation",
  },
  "col.target": {
    "zh-CN": "目标",
    "en-US": "Target",
  },
  "col.actions": {
    "zh-CN": "操作",
    "en-US": "Actions",
  },
  "col.exportId": {
    "zh-CN": "导出 ID",
    "en-US": "Export ID",
  },
  "col.rowCount": {
    "zh-CN": "行数",
    "en-US": "Rows",
  },
  "col.status": {
    "zh-CN": "状态",
    "en-US": "Status",
  },
  "col.expiresAt": {
    "zh-CN": "到期时间",
    "en-US": "Expires At",
  },
  "filter.title": {
    "zh-CN": "筛选审计记录",
    "en-US": "Filter Audit Records",
  },
  "filter.timeRange": {
    "zh-CN": "时间范围（北京时间）",
    "en-US": "Time Range (UTC+8)",
  },
  "filter.startTime": {
    "zh-CN": "开始时间",
    "en-US": "Start time",
  },
  "filter.endTime": {
    "zh-CN": "结束时间",
    "en-US": "End time",
  },
  "filter.allCategories": {
    "zh-CN": "全部类别",
    "en-US": "All Categories",
  },
  "filter.allOutcomes": {
    "zh-CN": "全部结果",
    "en-US": "All Outcomes",
  },
  "filter.endBeforeStart": {
    "zh-CN": "结束时间必须晚于开始时间",
    "en-US": "End time must be later than start time",
  },
  "filter.invalidTimeFormat": {
    "zh-CN": "{label}格式无效",
    "en-US": "Invalid {label} format",
  },
  "exportDialog.title": {
    "zh-CN": "选择导出字段",
    "en-US": "Select Export Fields",
  },
  "exportDialog.confirm": {
    "zh-CN": "生成导出",
    "en-US": "Generate Export",
  },
  "exportDialog.note": {
    "zh-CN": "导出只包含当前授权范围。发布和下载时会再次核对权限。",
    "en-US":
      "Exports include only your currently authorized scope. Permissions are re-verified on publish and download.",
  },
  "detail.title": {
    "zh-CN": "审计详情",
    "en-US": "Audit Event Details",
  },
  "detail.loading": {
    "zh-CN": "正在读取事件详情…",
    "en-US": "Loading event details…",
  },
  "analytics.kindGroupAria": {
    "zh-CN": "审计类型",
    "en-US": "Audit category",
  },
  "analytics.timeGroupAria": {
    "zh-CN": "统计时间",
    "en-US": "Time window",
  },
  "analytics.recentDays": {
    "zh-CN": "近 {days} 天",
    "en-US": "Last {days}d",
  },
  "analytics.loading": {
    "zh-CN": "正在加载统计数据…",
    "en-US": "Loading audit statistics…",
  },
  "analytics.beijingTime": {
    "zh-CN": "北京时间",
    "en-US": "UTC+8",
  },
  "analytics.trendTitle": {
    "zh-CN": "每日事件趋势",
    "en-US": "Daily Event Trend",
  },
  "analytics.distributionTitle": {
    "zh-CN": "结果与分类占比",
    "en-US": "Outcome & Category Breakdown",
  },
  "analytics.servicesTitle": {
    "zh-CN": "来源服务分布 Top 8",
    "en-US": "Top 8 Source Services",
  },
  "analytics.rankingTitle": {
    "zh-CN": "高频操作与资源排行",
    "en-US": "Top Operations & Resources",
  },
  "analytics.distCategory": {
    "zh-CN": "事件分类",
    "en-US": "By Category",
  },
  "analytics.distOutcome": {
    "zh-CN": "执行结果",
    "en-US": "By Outcome",
  },
  "analytics.rankOperation": {
    "zh-CN": "高频操作 Top 10",
    "en-US": "Top 10 Operations",
  },
  "analytics.rankResource": {
    "zh-CN": "目标资源 Top 8",
    "en-US": "Top 8 Resources",
  },
  "analytics.rankActor": {
    "zh-CN": "活跃主体 Top 8",
    "en-US": "Top 8 Actors",
  },
  "analytics.noFieldPerm": {
    "zh-CN": "无查看{field}统计的权限",
    "en-US": "No permission to view {field} statistics",
  },
  "analytics.emptyRange": {
    "zh-CN": "所选范围内暂无可见数据",
    "en-US": "No visible data in selected range",
  },
  "analytics.kpiTotal": {
    "zh-CN": "事件总量",
    "en-US": "Total Events",
  },
  "analytics.kpiVisibleRecords": {
    "zh-CN": "可见记录",
    "en-US": "Visible records",
  },
  "analytics.kpiSucceeded": {
    "zh-CN": "成功事件",
    "en-US": "Succeeded",
  },
  "analytics.kpiSuccessRate": {
    "zh-CN": "成功率 {rate}%",
    "en-US": "Success rate {rate}%",
  },
  "analytics.kpiSuccessRateEmpty": {
    "zh-CN": "成功率 —",
    "en-US": "Success rate —",
  },
  "analytics.kpiFailed": {
    "zh-CN": "异常与失败",
    "en-US": "Failed",
  },
  "analytics.kpiFailedCaption": {
    "zh-CN": "执行失败",
    "en-US": "Execution failures",
  },
  "analytics.kpiDenied": {
    "zh-CN": "授权拒绝",
    "en-US": "Denied",
  },
  "analytics.kpiDeniedCaption": {
    "zh-CN": "未获授权",
    "en-US": "Unauthorized attempts",
  },
  "analytics.kpiActiveActors": {
    "zh-CN": "活跃操作主体",
    "en-US": "Active Actors",
  },
  "analytics.kpiActiveServices": {
    "zh-CN": "活跃来源服务",
    "en-US": "Active Services",
  },
  "analytics.kpiDeduplicated": {
    "zh-CN": "按可见标识去重",
    "en-US": "Unique visible identifiers",
  },
  "retention.note": {
    "zh-CN": "清理仅回收超过保留期限的审计记录和过期导出。",
    "en-US": "Cleanup reclaims only audit events past retention and expired exports.",
  },
  "retention.editConfig": {
    "zh-CN": "编辑配置",
    "en-US": "Edit Settings",
  },
  "retention.cleanupNow": {
    "zh-CN": "立即清理",
    "en-US": "Clean Up Now",
  },
  "retention.savedSuccess": {
    "zh-CN": "审计配置已保存",
    "en-US": "Audit settings saved",
  },
  "retention.conflictError": {
    "zh-CN": "审计配置已变化，请刷新后重试",
    "en-US": "Audit settings changed remotely. Please refresh and try again.",
  },
  "retention.cleanupSuccess": {
    "zh-CN": "已清理 {events} 条事件和 {exports} 份导出",
    "en-US": "Cleaned up {events} events and {exports} exports",
  },
  "retention.cleanupBusyError": {
    "zh-CN": "清理任务正在执行，请稍后重试",
    "en-US": "Cleanup task is already running. Please try again later.",
  },
  "retention.cardRetentionTitle": {
    "zh-CN": "审计记录保留期限",
    "en-US": "Audit Log Retention",
  },
  "retention.daysUnit": {
    "zh-CN": "{days} 天",
    "en-US": "{days} days",
  },
  "retention.cardRetentionDesc": {
    "zh-CN": "超过保留期限的审计事件和过期导出文件将分批回收。",
    "en-US":
      "Audit events older than the retention period and expired exports are reclaimed in batches.",
  },
  "retention.cardDeliveryTitle": {
    "zh-CN": "投递历史保留期限",
    "en-US": "Delivery History Retention",
  },
  "retention.cardDeliveryDesc": {
    "zh-CN": "日分区维护时清理到期的投递历史，保留仍需投递或确认的记录。",
    "en-US":
      "Purges expired delivery history during partition maintenance while keeping pending items.",
  },
  "retention.cardExportMaxTitle": {
    "zh-CN": "单次导出最大行数",
    "en-US": "Max Rows per Export",
  },
  "retention.rowsUnit": {
    "zh-CN": "{rows} 行",
    "en-US": "{rows} rows",
  },
  "retention.cardExportMaxDesc": {
    "zh-CN": "导出结果超过上限时，请缩小时间范围或增加筛选条件。",
    "en-US": "Narrow the time range or add filters if query results exceed this limit.",
  },
  "retention.scheduleCleanupTitle": {
    "zh-CN": "自动保留清理调度",
    "en-US": "Automatic Retention Cleanup",
  },
  "retention.schedulePartitionTitle": {
    "zh-CN": "日分区与投递归档维护",
    "en-US": "Daily Partition & Delivery Maintenance",
  },
  "retention.modalTitle": {
    "zh-CN": "编辑审计配置",
    "en-US": "Edit Audit Settings",
  },
  "retention.retentionDaysLabel": {
    "zh-CN": "审计保留天数",
    "en-US": "Audit Retention (days)",
  },
  "retention.retentionDaysAria": {
    "zh-CN": "保留天数",
    "en-US": "Retention days",
  },
  "retention.retentionRangeHint": {
    "zh-CN": "范围：1 至 3650 天",
    "en-US": "Range: 1 to 3650 days",
  },
  "retention.deliveryDaysLabel": {
    "zh-CN": "投递历史保留天数",
    "en-US": "Delivery History Retention (days)",
  },
  "retention.exportMaxRowsLabel": {
    "zh-CN": "导出最大行数",
    "en-US": "Max Export Rows",
  },
  "retention.exportRangeHint": {
    "zh-CN": "范围：1 至 10000 行",
    "en-US": "Range: 1 to 10000 rows",
  },
  "retention.autoCleanupSwitch": {
    "zh-CN": "启用自动保留清理",
    "en-US": "Enable automatic retention cleanup",
  },
  "retention.partitionsSwitch": {
    "zh-CN": "启用日分区自动维护",
    "en-US": "Enable daily partition maintenance",
  },
  "retention.cleanupTriggerLabel": {
    "zh-CN": "清理触发方式",
    "en-US": "Cleanup Trigger Mode",
  },
  "retention.modeCron": {
    "zh-CN": "Cron 表达式",
    "en-US": "Cron Expression",
  },
  "retention.modeInterval": {
    "zh-CN": "固定间隔",
    "en-US": "Fixed Interval",
  },
  "retention.cleanupCronLabel": {
    "zh-CN": "清理 Cron 表达式",
    "en-US": "Cleanup Cron Expression",
  },
  "retention.cleanupIntervalLabel": {
    "zh-CN": "清理间隔（秒）",
    "en-US": "Cleanup Interval (seconds)",
  },
  "retention.partitionTriggerLabel": {
    "zh-CN": "分区触发方式",
    "en-US": "Partition Trigger Mode",
  },
  "retention.partitionCronLabel": {
    "zh-CN": "分区 Cron 表达式",
    "en-US": "Partition Cron Expression",
  },
  "retention.partitionIntervalLabel": {
    "zh-CN": "分区间隔（秒）",
    "en-US": "Partition Interval (seconds)",
  },
  "retention.timezoneLabel": {
    "zh-CN": "调度时区",
    "en-US": "Schedule Time Zone",
  },
  "retention.cleanupConfirmTitle": {
    "zh-CN": "确认清理过期数据",
    "en-US": "Confirm Expired Data Cleanup",
  },
  "retention.cleanupConfirmAction": {
    "zh-CN": "确认清理",
    "en-US": "Clean Up",
  },
  "retention.cleanupConfirmBody": {
    "zh-CN": "将按服务端单次批次上限立即清理已超过保留期限的审计事件与导出记录。",
    "en-US":
      "Immediately purges expired audit events and export records up to the server batch limit.",
  },
  "schedule.enabled": {
    "zh-CN": "已启用",
    "en-US": "Enabled",
  },
  "schedule.paused": {
    "zh-CN": "已暂停",
    "en-US": "Paused",
  },
  "schedule.intervalSpec": {
    "zh-CN": "固定间隔 · 每 {seconds} 秒",
    "en-US": "Fixed interval · Every {seconds}s",
  },
  "schedule.cronSpec": {
    "zh-CN": "Cron 表达式 ·",
    "en-US": "Cron ·",
  },
  "schedule.nextRun": {
    "zh-CN": "下次执行",
    "en-US": "Next run",
  },
  "schedule.noPlan": {
    "zh-CN": "暂无计划",
    "en-US": "Not scheduled",
  },
  "schedule.lastStatus": {
    "zh-CN": "最近状态",
    "en-US": "Last status",
  },
  "schedule.neverRun": {
    "zh-CN": "尚未执行",
    "en-US": "Never run",
  },
  "val.daysInteger": {
    "zh-CN": "保留天数必须为整数",
    "en-US": "Retention days must be an integer",
  },
  "val.daysRange": {
    "zh-CN": "保留天数需在 1 到 3650 天之间",
    "en-US": "Retention days must be between 1 and 3650",
  },
  "val.deliveryPrefix": {
    "zh-CN": "投递历史{error}",
    "en-US": "Delivery history: {error}",
  },
  "val.cleanupLabel": {
    "zh-CN": "清理",
    "en-US": "Cleanup",
  },
  "val.partitionLabel": {
    "zh-CN": "分区",
    "en-US": "Partition",
  },
  "val.intervalRange": {
    "zh-CN": "{label}间隔必须是 60 到 31536000 之间的整数秒",
    "en-US": "{label} interval must be an integer between 60 and 31536000 seconds",
  },
  "val.cronRequired": {
    "zh-CN": "请填写{label} Cron 表达式",
    "en-US": "Please enter a {label} Cron expression",
  },
  "val.exportMaxRange": {
    "zh-CN": "导出最大行数必须是 1 到 10000 之间的整数",
    "en-US": "Max export rows must be an integer between 1 and 10000",
  },
});
