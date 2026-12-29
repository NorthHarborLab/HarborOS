# Harbor DB 2.0.0

HarborOS 独立数据库管理与开发工作台软件包（版本 `2.0.0`），包含 Vue 3、Monaco Editor、`vxe-table` 虚拟网格和 `.NET 11` Linux x64 Native AOT 服务端。应用通过桌面 SDK（`@harbor/desktop-sdk 1.2.2`）访问自身后端，后端通过 `Harbor.AppSdk 0.3.0` 受控调用内核密钥库、单文件授权、通知与脱敏审计能力。

## 核心能力（2.0.0）

- **连接分组、环境警示色与安全锁**：支持 SQLite、PostgreSQL、MySQL/MariaDB 与 Redis 连接档案，提供目录分组（`groupName`）、环境语义警示色（开发绿 / 预发橙 / 生产红）与连接级只读安全锁。
- **多引擎差异化分层对象树**：原生呈现 PostgreSQL `Database -> Schema -> 分类目录`、MySQL `Database -> 分类目录` 与 SQLite `main -> 分类目录` 层级，支持表节点下钻展开字段、索引、外键、唯一键、检查约束、PG 排除约束/规则、触发器与分区子特性节点。
- **可视化设计器矩阵与 SQLite 智能表重建**：提供三引擎表设计器（含 SQLite 事务性智能表重建迁移器、MySQL 物理列重排 `MODIFY COLUMN ... FIRST/AFTER`、PostgreSQL 表注释/分区/规则/排除约束及 DDL 实时预览）、视图与物化视图设计器、函数/存储过程/MySQL 定时事件设计器（含参数化一键运行器）以及 PostgreSQL 角色/MySQL `user@host` 多级用户与权限矩阵设计器。
- **高密度数据网格与表配置文件**：支持三行可配置表头（字段名、数据类型/主外键徽标、字段注释）与双轨列拖拽排序（表头直接拖拽与配置面板编排），提供单页最高 `50,000` 行虚拟滚动浏览与大表按需 `COUNT(*)` 精确计数，支持 22 类运算符的参数化 `AND`/`OR` 嵌套组合筛选树、多列排序与按账号持久化的表配置文件（Table Profiles）及列级统计画像抽屉。
- **四合一单元格停靠编辑器、行内 CRUD/表单视图与有状态事务**：内置文本/JSON 格式化、十六进制视图、图像魔数识别预览与 `<iframe sandbox="">` 零权限网页预览四合一停靠式编辑器（支持最大 8 MiB 原始大字段按需读取）；支持网格行内增删改与单行表单视图无缝切换、脏变更集参数化 SQL 预览，以及跨请求有状态交互式事务（`BEGIN` / `COMMIT` / `ROLLBACK`、五档隔离级别、会话级串行锁、5 分钟空闲超时与进程退出自动回滚）。
- **智能 SQL 工作台与可视化执行计划**：支持多标签手动临时查询与命名保存 SQL（`saved_queries` 文件夹归档与最近 200 条 `query_history` 执行历史）、融合表/视图/字段类型与列注释的上下文 SQL 智能补全（IntelliSense）、多语句切分与选中执行、多结果集输出及可视化 `EXPLAIN` 执行计划树。
- **结构同步、外键拓扑数据同步与流式导入导出**：支持同引擎跨连接/跨库/跨模式结构同步（Monaco DiffEditor 并排 DDL 对比与外键拓扑部署）及外键拓扑数据同步（主键游标流式分块比对、按外键依赖拓扑顺序生成插入/更新/删除脚本并分批执行）；提供 7 种格式流式导出（CSV、TSV、JSON、NDJSON、SQL 转储、Markdown 与零反射 OpenXML `.xlsx`）、五步数据导入向导以及大型 `.sql` 脚本文件流式分句运行。
- **逆向 ER 图、会话监控与 Redis 工作台**：提供交互式 SVG 逆向 ER 关系图（外键拓扑连线与缩放漫游）、数据库活跃会话监控与受控终止连接，以及带 8 MiB 响应预算和 `require` / `verify-full` TLS 证书校验的 Redis UTF-8 键值工作台。

## 构建与验证

在 HarborOS 仓库根目录执行以下命令。构建需要 `.NET 11 SDK`、Native AOT 编译链接工具链、`Node.js 24 LTS`、`pnpm` 以及本地导出的 `Harbor.AppSdk 0.3.0`；桌面 SDK `@harbor/desktop-sdk 1.2.2` 已锁定在 `apps/harbor-db/web/vendor/`。

```sh
sdk/Harbor.Packager/bin/Release/net11.0/linux-x64/publish/harbor-packager check apps/harbor-db
bash scripts/verify/csharp-xml-comments.sh --roots apps/harbor-db
bash scripts/verify/csharp-style.sh --roots apps/harbor-db
bash scripts/verify/aot-boundary.sh --roots apps/harbor-db
bash apps/harbor-db/build-hpkg.sh
bash scripts/verify/forge-sandbox-verify.sh apps/harbor-db/stage
(cd apps/harbor-db/web && pnpm run typecheck && pnpm run lint && pnpm run test)
```

无参数构建产出干净的未签名 `apps/harbor-db/stage/` 目录，其中 `server/linux-x64/` 同时包含 Native AOT 可执行文件 `harbor-db-server` 与必需的 `libe_sqlite3.so`。

## 运行与安全审计约束

- 由 HarborOS 网关按需唤醒服务并注入应用套接字、私有目录、内核 SDK 套接字、实例令牌和显式在途账号上下文。`GET /status` 返回运行版本 `"2.0.0"`。
- 连接档案（`profiles`）、单表视图配置（`table_configs`）、命名保存 SQL（`saved_queries`）与最近 200 条执行历史（`query_history`）统一保存在 `$HARBOR_APP_DATA_DIR/db-studio.db`（WAL 模式），对 1.x 旧库幂等向后兼容且严格按桌面账号隔离。更新与删除连接档案采用乐观版本号并发校验；删除档案保留系统密钥库条目与目标业务数据库。
- SQLite 连接沿用 `sqliteFilePath` 单文件授权令牌契约，不信任客户端裸路径；每次打开均重新向内核解析有效授权并挂载 `sqlite3_set_authorizer` 阻断 `ATTACH`、`DETACH` 与 `PRAGMA writable_schema` 越界。临时文件关联打开强制只读；大型 `.sql` 文件通过 `/v2/io/sql-file/execute` 流式分句执行。
- PostgreSQL、MySQL 与 Redis 密码仅在系统密钥库加密保管，档案只存密钥引用（支持引用已有密钥或在保存时直接转交密钥库创建）。
- 所有写 SQL、行内/表单 CRUD、设计器 DDL、结构与数据同步部署、数据导入、数据库会话终止及 Redis 写操作均强制执行三道防线：先核验连接只读锁（`403` 拒绝），再对未确认请求返回 `HTTP 428` 触发前端二次确认，确认后**先向内核写入脱敏审计记录再执行变更**。有状态交互式事务通过会话级串行锁隔离并发请求，空闲满 5 分钟或后端停止时自动安全回滚。
