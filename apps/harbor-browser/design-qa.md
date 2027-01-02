# MistyBerry Browser 0.2.14 界面对照与验收

## 连接扩展和主脑的浏览器选择器

| 浏览器管理窗口 | Docker 桌面设置 |
| --- | --- |
| ![本机扩展下载、设备名称与配对](../../docs/screenshots/browser-0214-connect.png) | ![安装其他 Chrome 扩展的授权选项](../../docs/screenshots/browser-0214-settings.png) |

| 主脑深色宽窗口 | 主脑浅色窄窗口 |
| --- | --- |
| ![主脑选择浏览器和操作](../../docs/screenshots/mind-0113-browser-dark.png) | ![主脑窄窗口浏览器选择器](../../docs/screenshots/mind-0113-browser-light.png) |

以上使用 [Browser 候选包](tests/scout-browser.mjs)和 [Mind 界面测试](../harbor-mind/tests/chat-viewport.mjs)的模拟设备与桌面。配对码只在连接时使用，截图不包含真实用户数据。

- 在浏览器页展开「连接扩展」，确认关闭面板再返回时管理窗口仍保留连接。关闭窗口应断开连接。
- 选择 Docker + Selkies，检查其他扩展开关默认关闭。取消保存应恢复原选项，重新授权只影响新容器。
- 点击主脑输入框旁的地球图标，在同名设备间用末尾编号区分。切换目标或关闭面板应清空预览。只读页不显示滚动控件。切换明暗主题并在窄窗口检查按钮、列表和滚动。

## 0.2.13 变更

## 默认仓、桌面环境与诊断

![新版管理窗口显示默认个人仓与登录保存提示](../../docs/screenshots/browser-0213-launcher.png)

| 选择容器引擎后展开会话仓与代理 | 悬浮条的实时性能面板 |
| --- | --- |
| ![语言地区、时区和三个资源上限](../../docs/screenshots/browser-0213-settings.png) | ![传输采样和当前会话的网络与资源快照](../../docs/screenshots/browser-0213-diagnostics.png) |

启动页来自[桌面窗口测试](../../web/tests/browser-launcher.spec.ts)。设置和性能面板来自[候选包界面测试](tests/scout-browser.mjs)，使用模拟桌面和诊断数字演示内存提示，不能作为实际负载数据。

- 默认打开会话后再关闭，重开时应复用个人默认仓。选择匿名时提示关闭后清除，切换协作时不预选个人仓。
- 在设置中把内存改为 2 GiB，确认共享内存最高为 1024 MiB。取消后恢复原配置。授权保存后，仅新容器采用更改。
- 面板上部展示同屏传输，下部在打开和刷新时采样。点击刷新不应触发 Chrome 页面操作。窄窗口应能滚动到面板底部。
- 对比以下上版流程，检查侧栏、浮动工具、文件选择、内网授权和窗口行为仍然可用。

## 0.2.12 界面对照与验收

对照版本为 0.2.11 与 0.2.12。两组截图均由[浏览器管理窗口测试](../../web/tests/browser-launcher.spec.ts)在桌面 Shell 中生成，使用中文、深色主题和模拟账号。管理窗口为 940 × 604 CSS 像素。窗口内不展示真实网页、文件或登录信息。

## 启动和切换会话

| 0.2.11 | 0.2.12 |
| --- | --- |
| ![旧版管理窗口，侧栏有六个入口](../../docs/screenshots/browser-0211-launcher.png) | ![新版管理窗口，浏览器页可展开会话仓与代理](../../docs/screenshots/browser-0212-launcher.png) |
| ![旧浮动条含更多菜单](../../docs/screenshots/browser-0211-narrow.png) | ![新浮动条直接提供复制网址](../../docs/screenshots/browser-0212-narrow.png) |

- 管理窗口保留四个入口。展开「浏览器」页内的「会话仓与代理」，或点右上角的引擎名称，即可切换引擎。首次打开管理窗口不会启动会话。
- 手动打开默认选择「个人浏览」。选择「主脑协作」会使用独立登录资料。切换已有会话时点浮动条的「管理」，在「运行中的会话」点「继续浏览」。
- 打开浏览器后，管理窗口折叠为浮动条。指针移到顶边唤出，图钉切换固定。容器模式下，浮动条的关闭按钮结束当前会话。Chrome 原生最小化、最大化和还原按钮控制外窗。

## 授权和文件选择

| 点击声音左侧的网络图标 | 在网页中点上传 |
| --- | --- |
| ![确认当前会话的内网访问范围](../../docs/screenshots/browser-0212-network.png) | ![选择此设备或 MistyBerry 文件](../../docs/screenshots/browser-0212-picker.png) |

网络确认框显示当前仓名。点击「允许访问」并通过提权检查后，当前会话的所有标签页都可访问允许的内网地址和端口。再次点击网络图标可撤销。关闭会话后重开，同仓授权不会继承。

网页请求选择文件时，用户可以打开 MistyBerry 文件管理器或当前设备的选择器。取消时网页收不到文件。测试覆盖同名文件、多选、设备分块、拒绝乱序写入和过期请求。

## 复测方法

按[浏览器验收矩阵](../../docs/testing.md#mistyberry-browser-与主脑协作验收)准备 Shell 和候选包。将 `HARBOR_BROWSER_STAGE` 指向含 `manifest.json` 与 `web/` 的 Browser 候选目录，`HARBOR_BROWSER_QA_DIR` 指向已有的空目录。在仓库根目录运行以下命令。

```bash
(
  cd web
  pnpm build:shell
  HARBOR_TEST_WEB_SERVER_COMMAND="pnpm preview:shell" pnpm test:browser tests/window-settings.spec.ts tests/browser-launcher.spec.ts --workers=1
)
node apps/harbor-browser/tests/scout-browser.mjs "$HARBOR_BROWSER_STAGE"
```

在 320、480 和 760 像素宽的窗口检查控件溢出、侧栏展开和收起。用键盘上下方向键、Home 与 End 切换页面。拖动浮动条越过窗口边界后检查复位、固定状态与关闭按钮。打开管理窗口或文件选择框时，底层网页应停止接收输入。

上述界面测试模拟媒体流。实际容器需另按[验证和回退](README.md#验证和回退)检查，使用测试网页核对文件名和数据、Chrome 星标与 Ctrl+D 保存结果、鼠标前进后退和关闭后的容器回收。
