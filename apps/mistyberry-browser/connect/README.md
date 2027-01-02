# MistyBerry Connect 构建与验收

[用户安装与配对](../README.md#连接扩展) · [多浏览器协作决策](../../../docs/adr/0071-browser-connect.md) · [应用验收](../../../docs/testing.md#mistyberry-browser-与主脑协作验收)

## 同一套界面，两种权限

- 本机 ZIP 使用 `activeTab`、`scripting` 和 `storage`。为兼容自托管桌面的域名和端口，[跨网页通信](https://developer.chrome.com/docs/extensions/reference/manifest/externally-connectable)允许 HTTP 和 HTTPS 页面发起配对请求。扩展校验发起页面、来源和两分钟有效的单次配对码。用户核对来源后还要在目标标签页主动授权。只在可信局域网使用 HTTP，公网请使用 HTTPS。
- Docker 镜像只包含 `nativeMessaging` 权限。构建时移除网页配对声明和本机脚本。[Chrome 管理策略](https://support.google.com/chrome/a/answer/7517525?hl=en)从镜像本地安装 CRX3，原生消息宿主只接受固定扩展 ID。个人会话仅返回个人状态，协作会话经私有套接字查询状态或触发人工接管。额外扩展不能使用这个宿主。

## 日常构建

从仓库根目录执行。除[应用构建工具](../README.md#本地检查)外，还需 Python 3 和 Node.js。单独生成本机安装包只需 Python 3。

```bash
work=$(mktemp -d)
python3 apps/mistyberry-browser/connect/pack.py local "$work/mistyberry-connect.zip"
MISTYBERRY_STAGE_PARENT="$work" bash apps/mistyberry-browser/build-mbpkg.sh
python3 apps/mistyberry-browser/tests/connect-package.py "$work/mistyberry-browser"
cmp "$work/mistyberry-connect.zip" "$work/mistyberry-browser/web/mistyberry-connect.zip"
```

候选目录中 `web/mistyberry-connect.zip` 用于手动安装。`server/linux-x64/selkies-build.tar` 含镜像构建指令、离线 CRX、更新清单、策略和原生宿主。测试核对完整构建步骤、两种扩展的权限和共同文件。保留 Chrome 的扩展安装服务，容器仍按会话代理策略出站。镜像自检使用全新资料目录，等待扩展安装时调用原生宿主并生成 `/tmp/mistyberry-connect-ready`。复用旧仓时无需重复生成该文件。

## 维护 Docker 扩展签名

`docker-proof.json` 保存公钥和签名。普通构建只验证签名，不写入私钥。修改共用文件、Docker 清单或打包字节后，先审阅变动并更新扩展和镜像版本。仅在需要更换签名时执行以下操作。

```bash
work=$(mktemp -d)
cp apps/mistyberry-browser/server/SandboxAssets/chromium-managed-policy.json "$work/"
python3 apps/mistyberry-browser/connect/pack.py docker "$work" --renew
```

此操作在进程内生成一次性密钥，并替换仓库中的公钥和签名，Docker 扩展 ID 随之改变。复核生成的策略、原生消息来源和更新清单，重跑日常构建，在新仓和旧仓分别检查扩展安装及接管。不要将应用发布者私钥传给构建脚本或镜像。
