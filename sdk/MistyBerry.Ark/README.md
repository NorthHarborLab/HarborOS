# MistyBerry Ark 离线交接

`mistyberry-ark` 是在可信 Linux x64 主机上独立运行的工具。输入来自 MistyBerry Mind 中逐条勾选并复核的普通记忆。工具只处理显式交付的文件，不访问在线主脑、其他应用私库、内核、模型或网络。

## 适用范围

| 模式 | 交接范围 | 恢复时核对的 ID |
| --- | --- | --- |
| `archive` | 本次选中的有效记忆 | 导出账号的十进制编号 |
| `amber` | UTC 当年封存时的有效状态，包括往年形成且仍有效的条目和本次年度结语 | 导出账号的十进制编号 |
| `heirloom` | 本次明确同意传承、指定收件人的清单 | 区分大小写的收件人标识 |

主脑对账号、项目、用途和版本做一致性检查。受限、锁定、临时、已过期、未确认和外部来源条目均不得加入。传承只选明确允许交接的材料。保留不传承的内容应从选择中排除并设为仅本机或锁定。不要在选中的文本和结语中写秘密或凭据。

工具只接受受信任的本机导出文件 `mind-selection-v1`。首次封存必须在导出后 15 分钟内，允许本机时钟向前偏差 60 秒。内容包含 1 至 32 条独立记忆、来源账号和项目、UTC 秒时间及版本。工具拒绝重复或额外字段，离线时无法向原主机实时查询撤权，也无法证明用户可编辑的 JSON 来源。若授权发生变化，请作废原导出并重新核对。

## 构建与携带

在仓库根目录执行以下命令。构建机先备齐 [工程手册](../../docs/engineering.md) 所列的 .NET 11 和 Native AOT 依赖。

```bash
dotnet restore sdk/MistyBerry.Ark --locked-mode
dotnet publish sdk/MistyBerry.Ark -c Release -r linux-x64 --no-restore
```

随转移介质保存 `sdk/MistyBerry.Ark/bin/Release/net11.0/linux-x64/publish/` 中的 `mistyberry-ark` 与 `libe_sqlite3.so`。两者置于同一受信任目录，按发行方记录的摘要核对后再运行。下文假定该目录已加入 `PATH`。新机需要兼容的 Linux x64 系统库，无需安装 .NET、主脑或模型。归档内包含静态 HTML 阅读器、Markdown、字段说明、JSON 和 SQLite 子集，不携带执行程序或旧登录授权。

## 封存与分持

使用私有工作目录和加密临时存储。`selection.json` 是明文，须直接取自本次批准的导出。三个分片路径应由三位分持人分别指定在受控介质上，目录须已经存在且仅由其持有人访问。命令不覆盖已有输出。下面是示例路径，不含分片值。

```bash
umask 077
mistyberry-ark seal selection.json Amber-2026.mistyberry-ark /media/first/one.share /media/second/two.share /media/third/three.share
```

每次封存独立生成分区密钥和封装密钥，复用 [MistyBerry.Crypto](../../kernel/MistyBerry.Crypto/PartitionKeyEnvelope.cs) 和 [2-of-3 分片](../../kernel/MistyBerry.Crypto/ShamirSecretSharing.cs)。归档与分片分别生成。任意两张同版独立分片可恢复该次选定的分区。重复、混代和损坏分片会被拒绝。不要将两张分片日常保存在同一位置或与归档共同备份。

## 断网新机演练

先断开网络，在独立账号或隔离环境中核对介质、收到的归档版本和授权清单。两位分持人应独立核验申请者身份与现行许可后再提供分片。命令里的 ID 只检查交接对象，不能证明自然人身份。持有两份分片即拥有恢复能力。传承不得依据失联时长自动解锁。下例使用示例导出账号 `123`，传承模式替换为已核实的收件人标识。

```bash
mistyberry-ark verify Amber-2026.mistyberry-ark /media/first/one.share /media/third/three.share 123
mistyberry-ark find Amber-2026.mistyberry-ark /media/first/one.share /media/third/three.share 123 年度
mistyberry-ark restore Amber-2026.mistyberry-ark /media/first/one.share /media/third/three.share 123 Amber-2026
```

`verify` 完成分区认证、文件名集合与逐项 SHA-256 核验。`find` 只对快照中的可读文本和年度结语做字面检索，不执行历史指令，不写入在线记忆。检索词和输出可能留在终端记录中。涉及私密词汇时，优先在隔离的恢复目录中使用静态阅读器的本地搜索。

`restore` 仅向不存在的新目录重建资料。目录权限为 `0500`，文件权限为 `0400`。还原时从验证过的条目生成新 SQLite 表和静态页面，避免运行归档内程序或 SQL。`manifest.json` 记录本次重建各文件的 SHA-256。可用浏览器直接打开 `reader.html` 按 Ctrl + F 查找，也可读取 `notes.md` 或以只读方式查询 `snapshot.db` 中唯一的 `entries` 表。旧授权、票据、模型配置和执行状态不会恢复。恢复目录为明文，属主可改变权限，请在独立的加密介质或受控临时目录中使用。

按年重复离线读取和检索。测试时分别验证只有一份分片、重复分片、错误身份和损坏文件均不能恢复。失败时保留已验证的旧介质，不覆盖原档，在新目录重新演练。中断后检查工作区，按当地数据保管要求清理明文源、私有临时副本与未完成的输出。

## 轮换与撤销

```bash
mistyberry-ark rotate Amber-2026.mistyberry-ark /media/first/one.share /media/third/three.share 123 Amber-2026-v2.mistyberry-ark /media/first/v2.share /media/second/v2.share /media/third/v2.share
mistyberry-ark verify Amber-2026-v2.mistyberry-ark /media/second/v2.share /media/third/v2.share 123
```

轮换会更换分区、封装密钥和全部分片。轮换不增加资料、不改变收件人。若范围或收件人变更，须在主脑重新授权并封存。新版本拒绝旧分片，旧归档配合足够的旧分片依然可读。验证新版本后，分持人需逐一登记停用旧版本，并单独处置旧归档、旧分片、导出文件和历史明文副本。对离线流出的副本无法实施远程撤销。

## 测试

```bash
dotnet restore tests/MistyBerry.Kernel.Tests --locked-mode
dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore --filter FullyQualifiedName~ArkTests
```

[回归测试](../../tests/MistyBerry.Kernel.Tests/ArkTests.cs) 使用临时目录与合成数据，不需要生产凭据。覆盖任意两份分片、身份误配、损坏与缺项、跨代混用、拒绝覆盖、年度结语、静态阅读器转义、只读数据库重建和禁止迁移额外授权字段。

本轮另在同一台 Linux x64 主机以独立目录完成三种模式的主脑 HTTP 导出、Native AOT 工具封存、检索、恢复和轮换。尚未在第二台断网实机、独立物理分持介质或跨年更新后的系统上验收。未演练真实继承人身份核查、介质销毁和多年保存。年度回顾只读封存资料，不加载历史模型，也不接入在线主脑对话。
