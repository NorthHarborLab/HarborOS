# 桌面通知与角标

桌面 `Shell` 持有管理员认证会话，直接向单进程宿主内的 `Notification` 模块发起受控请求。跨源应用 iframe 不接收 bearer token，所有通知查询、订阅与已读操作均由 `Shell` 强制绑定当前实例的 `DesktopContext.appId`。

## 后端接口契约

| 接口                                     | 语义                                                     |
| ---------------------------------------- | -------------------------------------------------------- |
| `GET /api/notification/desktop/summary`  | 获取当前账号绝对未读摘要与同步游标                       |
| `GET /api/notification/desktop/messages` | 按当前应用读取消息列表，采用不透明游标分页与有界 `limit` |
| `POST /api/notification/desktop/read`    | 显式提交 `appId` 与 `messageIds` 标记已读                |
| `POST /api/notification/desktop/clear`   | 按 `scope` 和列表摘要的 `cursor` 清理当前账号的站内信，返回 `updated` 和 `summary` |
| `GET /api/notification/desktop/events`   | 授权 SSE 实时事件流，支持断线游标恢复与心跳              |

桌面 Shell 通过 [DesktopEventMultiplexer](../../../src/hosts/Harbor.Workbench/DesktopEventMultiplexer.cs) 的 `GET /api/identity/desktop/events` 接收聚合事件，使用 `notificationCursor` 恢复通知游标。表中的通知事件端点是通知模块自身的流。

摘要响应包含 `cursor`、`inboxUnreadCount` 以及各 `appId` 的 `unreadCount`。`Shell` 始终以服务端返回的绝对未读摘要覆盖本地计数，避免 SSE 重连或重复事件造成角标累加漂移；事件按唯一 ID 去重，游标对客户端保持不透明。

## 任务栏与站内信清理

点击任务栏时间或旁边的未读数，弹窗上方按应用分组显示当前页的站内信。每组先显示最新一条，点击数量可展开其余通知。打开单条可查看正文，更多操作中可查看完整的北京时间。关闭单条仅临时隐藏，重新加载或重新打开弹窗可恢复。未读数为零时隐藏角标。

面板使用[前端排版与主题规范](../../../docs/ui-design-system.md)。时钟使用 20 px，“通知”标题使用 16 px，消息标题和日期数字使用 14 px，时间戳与农历使用 12 px。小屏通过缩小间距适配，保留辅助文字的可读性。

下方卡片按本机时间显示时钟和月历。点击时间回到今天，右侧箭头折叠月历。月历用 `tyme4ts` 计算农历和节气，保留备忘提醒入口。专注默认 30 分钟，可按 5 分钟调整到 5 至 240 分钟。专注和手动勿扰都只暂停当前桌面的通知弹窗，未读数及模块订阅继续更新。关闭面板后计时继续，结束专注保留原有手动勿扰状态。刷新页面或退出登录会重置计时与勿扰。

有 `notification.inbox/read` 和 `notification.inbox/clear` 权限的用户可在站内信标题栏发起清理。默认只移出所有页中可见的已读消息（`scope=read`）。有 `notification.inbox/mark-read` 权限时，勾选“包括未读”并确认“清空全部”（`scope=all`）会同时将可见的未读消息标为已读。操作保留模块历史和投递记录，不影响其他接收人。

确认时提交列表响应的 `summary.cursor`。如果有新通知或已读状态变化，服务端返回 409，需重新加载后确认。清理成功后回到第一页并更新未读数。

## 渠道与个人策略

SDK 1.0.211 的 `notificationsAdmin` 提供渠道、编辑权限、密钥引用、配置保存、测试、级别策略、候选用户和目标分配八项操作。[通知配置](../../../src/services/Harbor.Notification/management/notification-channels/README.md) 使用 `notification.channel/read` 启动。写入渠道和级别策略时，Shell 将版本字符串无损编码为 JSON 整数，目标账号 ID 保持字符串。分配目标卡片使用候选项的可选字段 `telegramLabel` 显示昵称与用户名。

[个人中心](../../../src/services/Harbor.Identity/management/personal-center/README.md) 使用 `selfService.notificationPolicy()` 和 `updateNotificationPolicy(items)` 读写本人三级策略。邮箱、手机号和生日省略时保留原值，传入 `null` 清空。短信待 Android 网关接入。

个人资料和通知策略共用 [Telegram 绑定弹窗](../../../src/services/Harbor.Identity/management/personal-center/src/components/TelegramBindModal.vue)。`selfService.startTelegramBinding()` 获取机器人与一次性口令，`verifyTelegramBinding()` 在口令有效且页面可见时每 4 秒检查一次，用户也可以手动验证。绑定结果通过 `telegramBound`、`telegramUsername`、`telegramDisplayName` 和 `telegramBoundAt` 展示，确认解除时调用 `unbindTelegram()`。普通资料更新不接收 Telegram 投递标识。

## 模块侧行为约束

- SDK 的 `notifications.list`、`markRead`、`subscribe`、`onOpen` 以及 `badge.get`、`refresh`、`subscribe` 仅能作用于当前绑定的 `appId`。
- 用户点击桌面通知时，`Shell` 聚焦或启动目标应用并投递通知标识；仅打开应用窗口本身不会隐式将消息标为已读。
- 前端模块无法自行伪造生产通知；服务端按通知级别和接收人的个人策略投递。桌面站内信的已读状态与邮件、Telegram 的投递结果相互独立。敏感认证消息不进入普通桌面收件箱。

[研发工作台](../../../src/services/Harbor.DevAgent/management/dev-workbench/README.md#任务通知)使用模块收件箱。notificationId 是收件箱消息标识，reference.entityId 是会话事件标识。点击后由工作台核验目标，具备 notification.inbox/read 才能读取消息，定位成功且具备 notification.inbox/mark-read 才提交已读。完成消息不弹窗。

模块实现见 [Harbor.Notification](../../../src/services/Harbor.Notification/README.md)，整体验证方式见[验证指南](../../../docs/testing.md)。
