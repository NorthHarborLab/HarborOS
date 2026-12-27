# Vue 3 与 TypeScript 前端规范

## 技术栈与边界

- 新增前端使用 Vue 3、TypeScript，优先使用 Composition API 和 `<script setup lang="ts">`。Shell 必须使用 Pinia 与 Vue Router。跨视图共享状态由 Pinia 管理，多视图导航使用 Vue Router。单视图组件优先维护局部状态，无需注册未使用的插件。参考 [Vue 状态管理](https://vuejs.org/guide/scaling-up/state-management.html)与[路由指南](https://vuejs.org/guide/scaling-up/routing.html)。
- Shell 在 `web/apps/shell`，内部别名以 [工作区配置](../web/tsconfig.json) 为准。独立应用仅从锁定的 `@harbor/desktop-sdk` 公开出口消费共享能力与 UI，禁止导入 `@desktop/*` 或跨目录读取宿主源码。确认当前制品确实导出所需符号。
- 组件负责展示和交互，组合函数管理可复用行为，SDK 负责通信与类型。外部数据先以 `unknown` 接收并校验，禁止用宽泛类型断言代替协议校验。窗口关闭时回收订阅、计时器、Worker、对象 URL 和异步请求，防止状态写入下一个账号或窗口。
- 桌面桥接核验来源、实例、消息类型与能力。不得转发用户令牌或任意 URL。应用间打开窗口的意图不授予数据访问权。后端通过 SDK 或跨应用服务总线调用。

## 运行环境与国际化

| 场景 | 必须验证 |
| --- | --- |
| HTTPS 与受控 HTTP | 分别测试 Shell 和跨源 iframe。对剪贴板、UUID、Web Crypto、OPFS 做实际能力检测。复制失败允许手工复制并显示提示。加密能力不可用时明确停用相关功能，不得用弱随机数或明文替代 |
| 存储 | 安全上下文优先 OPFS SQLite，初始化失败或不可用时降级 IndexedDB 或内存。校验账号隔离、服务端同步、重新登录恢复和写入失败提示 |
| 多语言 | 默认 `zh-CN`，同时维护 `en-US`。标签、对话框、校验、错误、空状态、提示、辅助技术可读名称全部使用词典 `t(...)`。用户输入、技术标识与原始日志保留原文 |
| 时间与数字 | 使用当前 `locale` 的 `Intl.NumberFormat` 及使用当前 `timeZoneId` 的 `Intl.DateTimeFormat`。跨时区、夏令时与切换后已经打开的窗口必须验证。禁止把浏览器默认时区当作桌面偏好 |
| 隐私与交互 | `PresenceSampler` 不记录具体键值。双主题、键盘顺序、焦点恢复、缩放、动效与对比度遵循 [UI 设计规范](ui-design-system.md) |

`@harbor/desktop-sdk` 提供 `copyTextToClipboard`，调用方必须处理返回的失败状态。其他缺失能力先通过 [SDK 版本流程](sdk.md)补全公开契约。禁止假定 Shell 的全局兼容补丁自动覆盖独立应用。

## 提交前检查

执行[测试矩阵](testing.md)中对应的工作区与独立应用检查。变更公共组件时至少验证 Shell 与一个独立消费应用。附带生效主题、语言、访问协议、窗口尺寸和可复现步骤，截图使用脱敏数据。
