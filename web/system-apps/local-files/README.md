# MistyBerry File

浏览、管理与在线预览编辑宿主机本地文件，左侧保持“常用位置 + 下方独立滚动目录树”分层导航，提供独立的“磁盘与挂载（设备与驱动器）”卡片视图，并支持大文件与文件夹分片断点上传（含拖拽目录上传）、单文件与目录/多选流式 ZIP 下载、在线压缩/解压/浏览归档内容、图片/音乐/视频流式预览、Sudo 提权模式、35+ 语义文件图标、代码语法高亮与结构化树预览、POSIX 权限设置、目录大小递归统计、独立 SQLite 本地文件索引以及跨桌面应用双向 Intent 联动。归属 Storage 服务，以独立工程构建，通过固定 SDK 与 Shell 通信。

## 清单与权限

| 项目        | 当前源码声明                                                            |
| ----------- | ----------------------------------------------------------------------- |
| 应用 ID     | `local-files`                                                           |
| 包名 / 版本 | `@mistyberry/local-files` / `1.1.0`                                         |
| 菜单绑定    | `storage.local-file`                                                    |
| 启动权限    | `storage.local-file/read`                                               |
| 可选动作    | `create`、`edit`、`delete`、`move`、`copy`、`chmod`、`index`、`storage.file/read`、`storage.bucket/read`、`storage.bucket/edit` |
| 能力声明    | `storageManagement: "local-files"`、`bucketStorage: "full"`             |
| SDK 制品    | [mistyberry-desktop-sdk-1.0.226.tgz](vendor/mistyberry-desktop-sdk-1.0.226.tgz) |

MistyBerry File 同时支持浏览宿主机本机目录与已授权的云端逻辑桶（`bucket://<bucketKey>/<folderId?>`）：左侧「云端存储桶」与「磁盘与挂载」视图可直接挂载和切换逻辑桶，支持 Range 206 音视频流式预览、文本在线编辑、8 MiB 原生分片续传、单文件/多选即时流式 ZIP 下载、可控短期分享链接、远端对象只读缓存状态查看与一键清空，以及跨卷剪贴板粘贴触发服务端 `local <-> bucket` 后台流式直传。

[本机文件接口](../../../docs/database.md)为音视频提供默认 15 分钟的签名预览票据。播放器用 HTTP Range 请求所需片段，下载使用独立票据。

## 删除与还原

用工具栏、右键菜单或 Delete 键删除所选项目。确认后可以继续浏览，在桌面“任务与下载”查看成功数、失败数和进度。关闭文件窗口不会取消任务。

普通删除默认移入回收站。清空选择后，点击工具栏“回收站”查看原位置和移入时间。有新建权限时可以单行还原、跨页勾选或确认全部还原，每次最多 5,000 项。全部还原按打开列表时的记录校验，列表变动后需要刷新。提交后到“任务与下载”查看进度。原目录必须存在且可写。若已有同名项目，请先移开它再还原。每天清理移入已满 30 天的内容（默认策略，可在回收站弹窗内通过 `GET/PUT /api/storage/local-files/trash-policy` 自主调整开关、保留天数与调度周期，托管至 `MistyBerry.Tasks`，任务中心仅只读展示）。

在回收站跨页勾选后点击“永久删除选中”，一次最多 5,000 项。“清空回收站”包含本人所有页面的记录。两种操作均需确认，删除后无法还原。列表变化后请刷新并重新确认清空。提交后可在“任务与下载”查看成功和失败数量，任务不会清除后来移入的文件。

Sudo 模式、与服务进程身份不同的宿主机账号及符号链接暂不支持回收。移入失败会保留原文件。只有明确勾选“跳过回收站，永久删除”才会直接删除，无法从回收站还原。

## 打开与选择

主目录优先显示个人索引，后台读取实际目录并保留仍在当前页的选中项。目录树、挂载和索引统计独立加载。打开文件或修改内容时，宿主机重新检查路径和权限。

表格和网格都支持单击选择、Ctrl 单击切换、Shift 单击连续选择、Ctrl + Shift 单击追加区间。按住鼠标左键拖动可框选，Ctrl 框选切换命中项，Shift 框选追加，Esc 取消正在进行的框选。传输中的虚影不参与选择。

## 文件操作与进度

未选择时显示新建文件夹和上传菜单，剪贴板有内容时才显示粘贴。单选时按类型提供预览、打开目录或浏览归档，多选时只提供批量操作。压缩、解压、指定目标等操作在“更多”中。窄窗口下复制、剪切和删除保留图标与提示。

列表行使用手形指针，右侧保留属性和有权限的重命名，其他行操作放在“更多”。右键菜单按应用窗口的可用空间向左或向上展开，空间不足时可在菜单内滚动。

[传输任务](src/local-files/fileTransfers.ts)通过桌面“任务与下载”统一管理。列表与图标网格在目标目录显示[半透明条目](src/local-files/transferTargets.ts)，底部有进度条。进行中的目标不能被选中或打开。任务结束后刷新目录，以宿主实际返回的文件为准。多文件分别显示，目录上传按顶层目录汇总分片字节数。

复制与移动使用宿主现有的批量请求。执行期间按顺序读取目标属性，以文件字节数或目录直属子项数估计进度，未知时显示不定进度。目录进度不代表递归字节数。自动重命名的虚影名称根据可见同名项预计，最终名称以宿主处理结果为准。

## 分片断点上传、流式下载与在线归档

- **大文件与文件夹分片断点上传**：工具栏支持 **`上传文件`** 与 **`上传文件夹`**（`webkitdirectory` 保留 `webkitRelativePath`），并支持直接拖拽文件或目录到文件列表区；按会话返回的 `chunkSizeBytes` 切片并自动跳过服务端 `uploadedParts` 实现断点续传，可在“任务与下载”中取消或返回应用重试失败文件。关闭应用后需重新选择原文件。
- **单文件与目录/多选流式下载**：工具栏、行操作、右键菜单与预览弹窗均提供 **`下载`**，由 Shell 申请短期票据并读取实际下载流。目录与多选接收流式 ZIP，未提供总长度时只显示已接收量。支持文件保存选择器且用户操作仍有效时直接写入所选文件，其他情况由浏览器接收完整 Blob 后触发保存。
- **在线压缩、解压与归档内容浏览**：支持选中一项或多项执行 **`压缩为…`**（`zip` / `tar.gz` / `tar`，后台作业进度轮询与取消），并对 `.zip` / `.tar` / `.tar.gz` / `.tgz` 文件提供 **`浏览归档`**（`useVbenVxeGrid` 列出内部条目路径与大小）与 **`解压到…`**（支持 `rename` / `skip` / `overwrite` 冲突策略）。
- **Sudo 视图模式边界说明**：开启 Sudo 提权视图模式时，压缩/解压与分片上传入口自动置为 `disabled` 并提示“当前版本仅支持以普通进程用户身份执行压缩解压与分片上传”。

## 跨应用 Intent 联动

- **发出 Intent（打开方式联动）**：
  - 右键单个文件夹可针对该目录打开外部应用。右键文件区空白处或地址栏可对当前目录操作，提供 **`在此打开终端`**（唤起 `host-terminal` `{ intent: "open-local-cwd", cwd }`）、**`MistyBerry Code`**（唤起 `code-studio` `{ intent: "open-workspace", rootPath }`）、**`MistyBerry Agent`**（唤起 `dev-workbench` `{ intent: "open-project-path", rootPath }`）与 **`远程传输`**（唤起 `host-terminal` `{ intent: "open-remote-files", localPath }`）。
  - 文件列表行操作、右键菜单与在线预览工具栏：对文件夹支持 **`用编辑器打开`** 与 **`在此打开终端`**；对文本/代码文件支持 **`用编辑器打开`**（唤起 `code-studio` `{ intent: "open-workspace", rootPath, filePath }`）；对 `.db` / `.sqlite` / `.sqlite3` 文件支持 **`MistyBerry DB`**（唤起 `db-studio` `{ intent: "open-sqlite-file", filePath }`）。
- **接收 Intent**：
  - 在启动上下文与 `client.onWindowOpened` 解析 `parseAppIntent(params)` 中的 `reveal-path`（`{ path }`），自动切回文件浏览视图并进入目标路径；若目标为文件路径或读取目录返回非目录错误，自动回退至其父目录并高亮选中目标文件。

## 命令

```sh
corepack pnpm install --frozen-lockfile
corepack pnpm format
corepack pnpm format:check
corepack pnpm lint
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```
