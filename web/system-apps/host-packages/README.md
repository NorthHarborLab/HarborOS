# MistyBerry Apt

浏览并管理宿主机 Linux 已安装软件包（支持按包名、版本号或占用体积 `size` 双向排序与详情查看）、可更新补丁（安全更新高亮、单包升级与一键升级全部）与软件源仓库检索安装（含 `apt update` 软件源索引刷新）。主界面采用左侧可折叠图标导航轨与右侧紧凑工具栏/内容区结构。非交互软件包变更作业受核心生存保护包黑名单、`host.package/manage` 权限与短时 Sudo 提权会话保护，并在可折叠终端日志面板实时流式展示作业输出与退出码。归属 Host 服务，以独立前端工程构建，通过固定版本 SDK 与桌面 Shell 通信。

## 清单与权限

| 项目        | 当前源码声明                                                                    |
| ----------- | ------------------------------------------------------------------------------- |
| 应用 ID     | `host-packages`                                                                 |
| 包名 / 版本 | `@mistyberry/host-packages` / `1.1.3`                                               |
| 菜单绑定    | `host.package`                                                                  |
| 应用图标    | `mistyberry:host-packages`                                                          |
| 启动权限    | `host.package/read`                                                             |
| 可选动作    | `host.package/manage`、`host.package.source/read`、`host.package.source/manage` |
| 能力声明    | `hostPackages: true`                                                            |
| SDK 制品    | [mistyberry-desktop-sdk-1.0.221.tgz](vendor/mistyberry-desktop-sdk-1.0.221.tgz)         |

## 源管理

APT 主机授权 `host.package.source/read` 后显示“源管理”。读取 `sources.list` 和 `sources.list.d` 中的普通 `.list`、`.sources` 文件。新增源使用独立的 deb822 文件，支持二进制包及源码包。编辑保留原类型、架构和签名设置。停用保留配置，删除仅移除目标条目。含凭据、内嵌公钥或暂不支持的选项以只读提示代替原文。

写入同时需要软件包与源管理权限、HostAgent 和有效 Sudo。只填写可信的 HTTP(S) 地址。密钥环可指定系统已有的公开文件，留空使用系统信任配置。保存后点击“刷新软件源”更新索引。并发修改同一文件会触发冲突，请核对刷新后的条目。

## 命令

```sh
corepack pnpm install --frozen-lockfile
corepack pnpm lint
corepack pnpm format:check
corepack pnpm typecheck
corepack pnpm test
corepack pnpm build
corepack pnpm package
```

## 软件源检索与中英文词典

“可更新”和“软件源搜索”使用无分页 Vxe Grid，通过 `proxyConfig.response.list` 读取 SDK 返回的 `result`。“已安装”按服务端页码查询。搜索可按回车或点击放大镜提交，包名精确匹配优先。点击包名可在详情中对照软件名称、中文简介、英文原文和存在差异的本机描述。

APT 主机使用随模块打包的[只读词典](src/host-packages/debian.json.gz)。[查询逻辑](src/host-packages/catalog.ts)按包名建立内存索引。中文关键词先匹配软件名与简介，再向本机 APT 查询候选包。匹配过多时按相关性选取能放入 128 字符查询的候选项并显示提示。软件源搜索沿用每次最多 100 条的限制。词典不提供安装状态、版本或可执行操作，安装、升级、卸载仍使用宿主机返回的包名。未收录的包、没有译文的简介和非 APT 主机保留系统原文。

### 采集与更新

初始数据取自 Debian 13.8 trixie 的 [main/binary-amd64](https://deb.debian.org/debian/dists/trixie/main/binary-amd64/)（包含架构无关的软件包）、[Translation-zh_CN](https://deb.debian.org/debian/dists/trixie/main/i18n/) 和 [AppStream](https://deb.debian.org/debian/dists/trixie/main/dep11/)。[采集脚本](catalog/collect.py)依据同一份 Release 校验大小和 SHA-256，按包名及 Description-md5 关联官方翻译。AppStream 提供唯一对应的应用名和成对简介，缺失时使用源包名或组件名，保留技术专名。[校订表](catalog/reviewed.tsv)按包名覆盖英文名、中文名、中文简介。其余简介由本地模型翻译，页面标注“机译”。未通过重复文本与中文字符检查的译文回退到原文。

词典为 gzip 压缩的 JSON 数组，每行依次存储包名、英文名、中文名、英文简介、中文简介和简介来源（`reviewed`、`debian`、`appstream`、`machine` 或 `original`）。启动和普通构建不需要 Python 翻译依赖。点击“刷新软件源”只更新宿主机 APT 索引。

在模块目录运行以下命令可更新词典。使用带 LibYAML 的 PyYAML 6，换用空目录采集新快照。同一目录会复用已下载的文件和翻译缓存。省略模型参数时只复用已有词典中的机译和缓存。增量翻译另需 CTranslate2 4.9.4、SentencePiece 0.2.3 和本地 [OPUS-MT en-zh 模型](https://huggingface.co/gaudi/opus-mt-en-zh-ctranslate2/tree/dcd22168f08b99dd34c62bc2195e31dc2f04e90b)（含 model.bin、config.json、shared_vocabulary.json、source.spm、target.spm）。

```sh
python3 catalog/collect.py /path/to/snapshot --model /path/to/opus-mt-en-zh
corepack pnpm test
corepack pnpm package
```
