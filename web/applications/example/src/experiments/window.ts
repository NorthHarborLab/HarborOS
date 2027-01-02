import { createDesktopClient } from "@mistyberry/desktop-sdk";
import type { DesktopClient, LabAction, RecordResult } from "../definitions/types";
import { parseOpenParams } from "../definitions/values";
export function windowActions(client: DesktopClient, record: RecordResult): LabAction[] {
  return [
    {
      id: "ready",
      label: "读取运行上下文",
      description: "重新握手，查看应用、实例、环境、语言与打开参数。",
      apis: ["ready"],
      run: async () => {
        const context = await client.ready();
        return { ...context, sessionId: "已隐藏" };
      },
    },
    {
      id: "window.setTitle",
      label: "修改窗口标题",
      description: "标题由桌面宿主统一显示。",
      apis: ["window.setTitle"],
      fields: [{ key: "title", label: "窗口标题", initial: "桌面实验室", required: true }],
      run: (v) => client.window.setTitle(v.title!),
    },
    {
      id: "window.dirty",
      label: "标记未保存",
      description: "标记后尝试关闭窗口，观察桌面的未保存确认。",
      apis: ["window.setDirty(true)"],
      run: () => client.window.setDirty(true),
    },
    {
      id: "window.clean",
      label: "清除未保存标记",
      description: "恢复可以直接关闭的状态。",
      apis: ["window.setDirty(false)"],
      run: () => client.window.setDirty(false),
    },
    {
      id: "window.focus",
      label: "聚焦当前窗口",
      description: "请求宿主将实验室置于前景。",
      apis: ["window.focus"],
      run: () => client.window.focus(),
    },
    {
      id: "window.open",
      label: "打开模块并传参",
      description: "传递字符串、数字、布尔值或 null。打开自身可观察 window-opened 事件。",
      apis: ["window.open", "window.subscribeOpened"],
      fields: [
        { key: "appId", label: "模块 ID", initial: "desktop-example", required: true },
        {
          key: "params",
          label: "打开参数 JSON",
          initial: '{"source":"laboratory","sample":1}',
          required: true,
          multiline: true,
        },
      ],
      run: (v) => client.window.open(v.appId!, parseOpenParams(v.params!)),
    },
    {
      id: "window.close",
      label: "关闭当前窗口",
      description: "实际关闭实验室；可从开始菜单重新打开。",
      apis: ["window.close"],
      confirmation: "执行后本窗口将关闭，未保存标记仍由宿主处理。",
      run: () => client.window.close(),
    },
    {
      id: "client.destroy",
      label: "销毁临时客户端",
      description: "创建独立客户端完成握手后销毁，验证重复销毁和后续调用拒绝；当前实验室保持连接。",
      apis: ["createDesktopClient", "destroy"],
      run: async () => {
        const temporary = createDesktopClient();
        try {
          await temporary.ready();
        } finally {
          temporary.destroy();
          temporary.destroy();
        }
        try {
          await temporary.theme.get();
        } catch (error) {
          if (error instanceof Error && error.message.includes("destroyed")) {
            record("temporary.destroy", "event", error.message);
            return { destroyed: true, laterRequestRejected: true };
          }
          throw error;
        }
        throw new Error("销毁后的客户端仍接受请求");
      },
    },
  ];
}
