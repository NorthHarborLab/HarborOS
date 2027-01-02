# MistyBerry DB 2.1.2

MistyBerry 独立数据库管理与开发工作台软件包（版本 `2.1.2`），包含 Vue 3、Monaco Editor、`vxe-table` 虚拟网格和 `.NET 11` Linux x64 Native AOT 服务端。应用通过桌面 SDK（`@mistyberry/desktop-sdk 1.2.3`）访问自身后端，后端通过 `MistyBerry.AppSdk 0.3.0` 受控调用内核密钥库、单文件授权、通知与脱敏审计能力。

## 核心能力（2.1.2）

- **Win11 中性顶部上下文栏、连接快速切换器与按需折叠活动栏**：对标 MistyBerry Code 与 Windows 11 Fluent Design 采用纯净克制的 40px 中性顶栏（`--surface-muted`，无整栏环境染色或霓虹顶线），左侧提供 28px 连接快速切换下拉面板（`6px` 语义环境圆点、连接名与静音引擎短标 `PG` / `MySQL` / `SQLite` / `Redis`，支持键盘方向键与 `Esc` 切换已保存连接及临时 SQLite 文件）、极简等宽路径面包屑（`/ db / schema`）与低饱和细框 `只读` / `生产` / `预发` 微标签，右侧提供 28px 轻量操作组（已有连接时取消常驻实心蓝按钮，刷新收敛为 `28×28` 纯图标按钮）；配合左侧 44px 垂直图标活动栏（`资源管理器`、`查询与历史`、`同步与工具箱`、`已打开标签`）与按需展开的工作台抽屉保持高信噪比留白。
- **连接分组、环境警示色与双模式密码/个人密钥支持**：支持 SQLite、PostgreSQL、MySQL/MariaDB 与 Redis 连接档案，提供目录分组（`groupName`）、环境语义警示色（开发绿 / 预发橙 / 生产红）与连接级只读安全锁；连接密码支持**直接输入自动加密托管至系统密钥库**与**引用已有密钥库条目**（含 `personal:` 个人密钥与服务密钥，配合桌面系统密钥选择器 `?scope=all` 授权即用）。
- **文件夹树形资源管理器与全链路加载反馈**：分组、数据库、模式、分类目录（表、视图、物化视图、函数、查询、序列、类型、用户）及表下钻子特性目录统一呈现 IDE 文件夹树（`Folder` / `FolderOpen` 图标、树引导线与数量徽标），展开节点或测试连接时直接在左侧折叠箭头处渲染原位旋转加载圆圈；打开表、设计器或执行 SQL 时工作区标签页图标与主画布同步展示 Fluent 加载动画遮罩，失败时提供显式错误提示与重试按钮。
- **后端连接池与大表秒开性能架构**：服务端内置线程安全 `RelationalConnectionPool`（PostgreSQL 按连接指纹复用 `NpgsqlDataSource` 连接池、MySQL 启用连接池并支持瞬断自动清池重试 1 次、连接更新/删除与进程退出自动清池释放）；点击连接按需懒加载目录层级，打开表默认跳过阻塞式全表计数（`includeTotalCount: false`，状态栏提供按需 `精确计数`）并支持 `AbortController` 自动中止在途旧请求，SQL 标签按需懒加载单语句轻量列元数据接口 `/v2/catalog/autocomplete-columns`。
- **词条式组合筛选、三处直接排序与单元格原地直编 SQL 提交**：提供三行可配置表头（字段名、数据类型/主外键徽标、字段注释）、单页最高 `50,000` 行虚拟滚动、Navicat 紧凑词条式（Token Pill）22 类参数化 `AND`/`OR` 组合筛选栏（附带实时 `WHERE` 预览）以及表头排序按钮（支持 `Shift` 多列叠加）、`列与排序` 抽屉与筛选栏三处双向同步排序；双击单元格（或按 `Enter` / `F2`）即可原地聚焦直编（含布尔下拉与 `NULL` 置空），点击工具栏 `保存修改 (N)` 直接生成方言转义的参数化 `INSERT / UPDATE / DELETE` SQL 提交，并支持四合一停靠式大字段编辑器（上限 8 MiB）与跨请求有状态交互式事务（5 分钟空闲自动回滚）。
- **PostgreSQL 大小写敏感智能 SQL 工作台与可视化执行计划**：支持文件夹归档的命名保存 SQL（`saved_queries`）与最近 200 条执行历史（`query_history`）；`sqlIntelliSense` 自动识别 PostgreSQL / SQLite 混合大小写标识符（如 `Id`、`ParentId`）补全双引号并注入字段类型与中文注释，SQL 生成器与多结果集表头 100% 原样保留大小写，同时支持可视化 `EXPLAIN` 执行计划树。
- **结构同步、外键拓扑数据同步与流式导入导出**：支持同引擎跨连接/跨库/跨模式结构同步（Monaco DiffEditor 并排 DDL 对比与外键拓扑部署）及外键拓扑数据同步（主键游标流式分块比对、按外键依赖拓扑顺序生成插入/更新/删除脚本并分批执行）；提供 7 种格式流式导出（CSV、TSV、JSON、NDJSON、SQL 转储、Markdown 与零反射 OpenXML `.xlsx`）、五步数据导入向导以及大型 `.sql` 脚本文件流式分句运行。
- **逆向 ER 图、会话监控与 Redis 工作台**：提供交互式 SVG 逆向 ER 关系图（外键拓扑连线与缩放漫游）、数据库活跃会话监控与受控终止连接，以及带 8 MiB 响应预算和 `require` / `verify-full` TLS 证书校验的 Redis UTF-8 键值工作台。

## 构建与验证

在 MistyBerry 仓库根目录执行以下命令。构建需要 `.NET 11 SDK`、Native AOT 编译链接工具链、`Node.js 24 LTS`、`pnpm` 以及本地导出的 `MistyBerry.AppSdk 0.3.0`；桌面 SDK `@mistyberry/desktop-sdk 1.2.3` 已锁定在 `apps/mistyberry-db/web/vendor/`。

```sh
sdk/MistyBerry.Packager/bin/Release/net11.0/linux-x64/publish/mistyberry-packager check apps/mistyberry-db
bash scripts/verify/csharp-xml-comments.sh --roots apps/mistyberry-db
bash scripts/verify/csharp-style.sh --roots apps/mistyberry-db
bash scripts/verify/aot-boundary.sh --roots apps/mistyberry-db
bash apps/mistyberry-db/build-mbpkg.sh
bash scripts/verify/forge-sandbox-verify.sh apps/mistyberry-db/stage
(cd apps/mistyberry-db/web && pnpm run format:check && pnpm run typecheck && pnpm run lint && pnpm run test)
```

无参数构建产出干净的未签名 `apps/mistyberry-db/stage/` 目录，其中 `server/linux-x64/` 同时包含 Native AOT 可执行文件 `mistyberry-db-server` 与必需的 `libe_sqlite3.so`。

## 运行与安全审计约束

- 由 MistyBerry 网关按需唤醒服务并注入应用套接字、私有目录、内核 SDK 套接字、实例令牌和显式在途账号上下文。`GET /status` 返回运行版本 `"2.1.1"`。
- 连接档案（`profiles`）、单表视图配置（`table_configs`）、命名保存 SQL（`saved_queries`）与最近 200 条执行历史（`query_history`）统一保存在 `$MISTYBERRY_APP_DATA_DIR/db-studio.db`（WAL 模式），对 1.x / 2.0 旧库幂等向后兼容且严格按桌面账号隔离。更新与删除连接档案采用乐观版本号并发校验并自动清理对应连接池缓存；删除档案保留系统密钥库条目与目标业务数据库。
- SQLite 连接沿用 `sqliteFilePath` 单文件授权令牌契约，不信任客户端裸路径；每次打开均重新向内核解析有效授权并挂载 `sqlite3_set_authorizer` 阻断 `ATTACH`、`DETACH` 与 `PRAGMA writable_schema` 越界。临时文件关联打开强制只读；大型 `.sql` 文件通过 `/v2/io/sql-file/execute` 流式分句执行。
- PostgreSQL、MySQL 与 Redis 密码仅在系统密钥库加密保管，档案只存密钥引用（支持直接输入密码由服务端加密托管入库，或通过 `GET /v2/secrets` / 系统密钥选择器借用已向 `mistyberry-db` 授权的服务密钥与 `personal:` 个人密钥）。
- 所有写 SQL、行内/表单 CRUD、设计器 DDL、结构与数据同步部署、数据导入、数据库会话终止及 Redis 写操作均强制执行三道防线：先核验连接只读锁（`403` 拒绝），再对未确认请求返回 `HTTP 428` 触发前端二次确认，确认后**先向内核写入脱敏审计记录再执行变更**。有状态交互式事务通过会话级串行锁隔离并发请求，空闲满 5 分钟或后端停止时自动安全回滚，`ApplicationStopping` 同时释放全部连接池资源。
