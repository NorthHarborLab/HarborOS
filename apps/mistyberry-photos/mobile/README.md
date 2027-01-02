# Android 手机照片与短视频单向备份

从手机选定目录定时投递原件，在 MistyBerry 相册中逐项审核另存。**手机的“已投递”只表示进入待审区。请在接收端完成另存并核对文件后再决定如何管理手机原件。** 客户端不会删除手机文件，也不能列出或下载接收端的任何文件。

## 准备接收端

1. 使用已包含[手机备份协议](../../../docs/adr/0012-photo-mobile-backup.md)的内核和相册。原 0.6.0 普通只写收集链接不能用于原件备份。
2. 管理员按[独立 HTTPS 域名说明](../../../docs/mistyberry-photos.md#共享与收件)配置 `MistyBerry__ExternalShareOrigin`。仅接受可信证书和默认 443 端口的专用域名。反代应保留 `Host`、`Origin`、`Content-Length` 和 `X-Transfer-Key`，不要记录密钥头、请求体或桌面会话。未启用时其他相册功能照常可用。
3. 接收人用自己的账号进入相册，选择允许后台处理、预览、读取原件及对外发布的目录。打开「共享 → 外链与收件箱」，选择关联授权和「手机备份 · 保留原件」，选择 1、7 或 30 天并生成凭证。实际期限还受目录授权约束。
4. 每台手机签发一份，分别把链接及访问码交给本人手机，确认接收主机和目录校验码。凭证仅显示一次。请勿放进聊天记录、脚本参数、环境变量或公开目录。手机仅获只写凭证，目录选择不会赋予手机原件访问权。

## 构建和安装

客户端为 Python 标准库 zipapp。维护者在仓库根目录运行以下命令。产物是单独的手机程序，无需在服务器安装 Python。

```sh
python3 -m zipapp apps/mistyberry-photos/mobile/client -o /tmp/mistyberry-photos.pyz
python3 -I /tmp/mistyberry-photos.pyz --help
sha256sum /tmp/mistyberry-photos.pyz
```

在 Android 上从同一可信来源安装 [Termux](https://github.com/termux/termux-app#installation) 和 [Termux:API](https://github.com/termux/termux-api)。两者需要相同签名。打开 Termux，安装依赖并授予读取所选照片的权限。

```sh
pkg install python termux-api
termux-setup-storage
```

将构建好的程序传到手机的 Download，核对下方第一条命令输出与维护者给出的 SHA-256 一致后，再复制到 Termux 私有目录。以下操作都在 Termux 执行。

```sh
sha256sum ~/storage/downloads/mistyberry-photos.pyz
install -m 500 ~/storage/downloads/mistyberry-photos.pyz ~/mistyberry-photos.pyz
python -I ~/mistyberry-photos.pyz setup
```

按提示粘贴完整链接和单独的访问码，两者都不回显。核对域名及 8 位目录校验码。逐行输入一个或多个照片目录，如 `~/storage/dcim/Camera`。留空结束，核对解析后的路径，再输入接收域名确认。程序先验证 TLS 和目录授权，成功后才写入 `~/.mistyberry-photo-backup/device.json`。目录权限为 0700，配置文件为 0400，凭证以明文保存在 Termux 私有空间。请勿把该目录同步到其他设备或授权不可信的 Termux 脚本。

## 手动验证与后台运行

先在可信网络上用一张非敏感测试照片试传。手动运行使用当前网络。为避免打断相机写入，最后修改不足 10 秒的文件留待下一轮。

```sh
python -I ~/mistyberry-photos.pyz run
python -I ~/mistyberry-photos.pyz status
```

在「外链与收件箱 → 待审核」确认来件。审核图只展示去元数据后的首帧。选择「审核通过并另存」，指定对应格式的新文件名。原件可能保留位置、设备信息、声音及其他附加数据。拒收或撤销来源可能移除待审原件。手机不会因此自动重新投递同一内容。

核对试传成功后启用[周期任务](https://github.com/termux/termux-api-package/blob/master/scripts/termux-job-scheduler.in)，再检查任务编号。保持程序位置不变。

```sh
python -I ~/mistyberry-photos.pyz schedule
termux-job-scheduler --pending
```

作业请求约每 15 分钟运行一次，要求非计量网络和非低电量，并请求重启后保留。Android 省电、强行停止、网络和权限都可能延迟或阻止执行。请在锁屏后、重启后分别用新增测试照片验证任务状态和实际收件。开发环境已验证命令参数及本地 HTTPS 协议，尚未做 Android 真机驻留测试。

## 容量和恢复

- 仅发送明确选择的可读目录及其子目录。跳过隐藏文件、符号链接、含 `.nomedia` 或 `.mistyberryignore` 的目录。支持 JPEG、PNG、WebP、HEIC、HEIF、AVIF、MP4 和 MOV。以实际文件头和解码结果为准。空文件、超过 64 MiB 的文件和其他扩展名不投递。
- 每账号手机备份区最多 100 件、512 MiB。首片即预留完整大小和最多 512 KiB 审核图空间。普通收集仍单独限制每张 8 MiB、每账号 100 张及 64 MiB，另存时仅保留重新编码的 JPEG。达到额度后请先处理待审来件。
- 每轮最多提交 40 个 1 MiB 分片，扫描窗口 4 分钟，较大视频可能需要多轮。网络失败时先退避重试，随后按调度继续。每次收到确认才记录偏移。相册后台每 5 分钟检查一次，回收过期和超过 24 小时未继续的残片，客户端下次从头投递该文件。相同接收域名和目录代次用本机 SHA-256 去重。更换目录授权、接收人或设备会产生独立记录。
- `status` 中 `delivered` 为进入待审区的数量，`sending` 为未完成，`invalid` 为被拒的格式或摘要，`oversize` 为空或过大，`unreadable` 为不可读，`changing` 为正在更新，`cached` 和 `duplicate` 为未变化或重复。修复问题后用 `retry` 重查无效项，已成功投递的内容仍会去重。
- 链接过期或被撤回后，每轮开始的授权校验会阻止发送媒体。重新签发并运行 `setup` 可换发凭证。撤回链接会清除未完成分片，已完成来件仍待接收人处理。撤销目录授权前请完成审核和另存。

## 暂停、取消和撤回

```sh
python -I ~/mistyberry-photos.pyz pause
python -I ~/mistyberry-photos.pyz resume
python -I ~/mistyberry-photos.pyz retry
python -I ~/mistyberry-photos.pyz cancel
```

按需选择一条。暂停会阻止下一片，已经在途的分片可能完成。取消只撤销本客户端登记的作业。停用或设备丢失时请在相册「有效链接」中立即撤回相应凭证。已另存的文件不受撤回影响。

## 隔离测试

从仓库根目录运行。需要本机 Python、OpenSSL 和回环套接字。测试使用临时证书和合成载荷，不连接真实外部域名。原生代理、实际解码和单文件另存由 `NativePhotoDirectoryRoundTrip` 及相册 `MobileBackupTests` 覆盖。

```sh
python3 -B -m unittest discover -s apps/mistyberry-photos/mobile/tests -v
```
