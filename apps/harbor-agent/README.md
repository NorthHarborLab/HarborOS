# Harbor Agent 1.6.0

Harbor Agent 是独立的 HarborOS 软件包。前端使用 Vue 3 和[桌面 SDK 1.2.0](web/vendor/harbor-desktop-sdk-1.2.0.tgz)。后端使用 .NET 11 Native AOT、Harbor.AppSdk 0.3.0 和 Microsoft.Data.Sqlite 11.0.1。

## 构建和验收

在 HarborOS 根目录运行以下命令。构建需要已导出的 NuGet SDK、可用的本机 NuGet 回退缓存、Node.js 24 和 pnpm 10。

```bash
bash scripts/verify/csharp-xml-comments.sh --roots apps/harbor-agent/server
bash scripts/verify/csharp-style.sh --roots apps/harbor-agent/server
bash scripts/verify/aot-boundary.sh --roots apps/harbor-agent/server
bash apps/harbor-agent/build-hpkg.sh
node apps/harbor-agent/tests/smoke.mjs
pnpm --dir apps/harbor-agent/web test
```

无参数构建会生成 `stage/`，其中包含静态前端、清单、原生后端和 SQLite 运行库。发布时可传入签名私钥、公钥和输出包路径，脚本会打包并验签。签名密钥不进入暂存目录。

```bash
bash apps/harbor-agent/build-hpkg.sh "$PRIVATE_KEY" "$PUBLIC_KEY" apps/harbor-agent/.local/harbor-agent-1.6.0.hpkg
```

`tests/smoke.mjs` 从暂存目录启动原生后端，在应用的 `.local/` 下创建临时 Git 仓库和 Unix 套接字。用本机 Git 验证文件、提交及检查点，并以模拟的内核响应验证 SDK 契约。测试结束时删除临时目录。真实引擎授权、桌面票据和宿主机访问仍依赖安装环境。

## 运行方式

- 内核提供 `HARBOR_APP_SOCKET`、`HARBOR_KERNEL_SDK_SOCKET`、`HARBOR_APP_INSTANCE_TOKEN` 和 `HARBOR_APP_DATA_DIR`。后端检查网关注入的调用者身份。项目设置、会话、事件、待发指令、检查点和审阅保存在私有的 `agent.db`。
- 项目根目录来自 OS 共享工作区。移除主项目会注销共享登记，保留原始仓库文件。并行工作树使用 Git 创建和移除。
- 选择 HarborOS AI 后，可按轮次开启只读工具或直接编辑。直接编辑允许模型在本轮读写工作区。写入前获取文件租约并检查版本，完成或失败后释放租约。
- Codex 和 agy 统一经内核 AI 模块 `POST /sdk/v1/ai/cli/turns/stream`在内核核验的共享工作区中流式执行，由内核统一处理协议解析、会话续接、预算门控、取消强杀与调用账本落库；应用本身不再通过 `host.exec` 直接拉起 CLI 进程。Claude 仅作本机可用性探测。
- `GET /sessions/{id}/stream?afterSeq=N` 从持久事件表继续发送，支持 `Last-Event-ID`。窗口通过队列版本和会话序号派发待发指令。终端使用桌面 SDK 签发的 WebSocket 票据，预览通过系统签发的单次引导地址打开。
- 工作台和编辑器的开发接口全部通过本应用后端转发。参考工作台的额外功能，如容器、SSH 密钥管理、语言服务器、调试适配器和浏览器自动化，未在此版本实现，对应调用返回 `501 unsupported`。
