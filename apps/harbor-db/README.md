# Harbor DB 1.0.0

HarborOS 独立软件包，包含 Vue 3、Monaco 和 Linux x64 Native AOT 服务端。应用通过桌面 SDK 访问自己的后端，后端通过 Harbor.AppSdk 调用内核能力。

## 构建与验证

在 HarborOS 根目录执行以下命令。构建需要 .NET 11、Native AOT 编译工具链、Node.js、pnpm 和本地导出的 Harbor.AppSdk 0.1.0。桌面 SDK 1.0.221 已放入 web/vendor。

```sh
bash scripts/verify/csharp-xml-comments.sh --roots apps/harbor-db/server
bash scripts/verify/csharp-style.sh --roots apps/harbor-db/server
bash scripts/verify/aot-boundary.sh --roots apps/harbor-db/server
bash apps/harbor-db/build-hpkg.sh
(cd apps/harbor-db/web && pnpm lint && pnpm test)
```

无参数构建生成 stage/，其中 server/linux-x64/ 同时包含原生可执行文件与必需的 libe_sqlite3.so。使用发布方密钥构建签名包时，传入私钥、公钥和输出文件。构建脚本会调用 harbor-packager 验签。

```sh
bash apps/harbor-db/build-hpkg.sh "$PRIVATE_PEM" "$PUBLIC_PEM" apps/harbor-db/.local/harbor-db-1.0.0.hpkg
```

## 运行约定

- 由 HarborOS 网关启动服务并注入应用套接字、私有目录、内核 SDK 套接字、实例令牌和请求账号。GET /status 可检查服务版本。
- 档案保存到 $HARBOR_APP_DATA_DIR/db-studio.db，按账号隔离。更新和删除使用版本号检测并发修改。删除档案保留系统密钥和目标数据库。
- SQLite 沿用桌面契约的 sqliteFilePath 字段，该字段仅承载授权令牌。每次操作都重新向系统解析权限。临时打开始终只读，授权失效时需重新选取文件。仅携带路径的文件意图会唤起系统选择器。SQL 文件最多 1 MiB，只载入编辑器。
- 网络数据库可在系统密钥选择器中选择或创建密码。后端也支持在保存请求中将新密码直接转交系统密钥库，档案只存引用。
- SQL 和 Redis 写入先检查只读锁，再以 HTTP 428 请求确认。用户确认后，后端先记录脱敏授权事件，再执行操作。授权事件不代表执行成功。多条 SQL 依次执行，不保证整个批次原子提交。
- Redis 客户端面向 UTF-8 文本，单次请求响应预算为 8 MiB，超限或编码无效时拒绝编辑。选择 require 或 verify-full 可启用 TLS 和服务器证书验证。
