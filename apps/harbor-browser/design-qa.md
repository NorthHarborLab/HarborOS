# Harbor Browser 0.2.12 界面对照与验收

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
| ![确认当前会话的内网访问范围](../../docs/screenshots/browser-0212-network.png) | ![选择此设备或 HarborOS 文件](../../docs/screenshots/browser-0212-picker.png) |

网络确认框显示当前仓名。点击「允许访问」并通过提权检查后，当前会话的所有标签页都可访问允许的内网地址和端口。再次点击网络图标可撤销。关闭会话后重开，同仓授权不会继承。

网页请求选择文件时，用户可以打开 HarborOS 文件管理器或当前设备的选择器。取消时网页收不到文件。测试覆盖同名文件、多选、设备分块、拒绝乱序写入和过期请求。

## 复测方法

按[浏览器验收矩阵](../../docs/testing.md#harbor-browser-与主脑协作验收)准备 Shell 和候选包。将 `HARBOR_BROWSER_STAGE` 指向含 `manifest.json` 与 `web/` 的 Browser 候选目录，`HARBOR_BROWSER_QA_DIR` 指向已有的空目录。在仓库根目录运行以下命令。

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
