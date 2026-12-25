import type { DesktopClient, LabAction, RecordResult } from "../definitions/types";
const kinds = ["info", "success", "warning", "error", "failed"] as const;
const labels = { info: "信息", success: "成功", warning: "警告", error: "错误", failed: "失败" };
export function feedbackActions(client: DesktopClient, record: RecordResult): LabAction[] {
  return [
    ...kinds.map((kind) => ({
      id: `message.${kind}`,
      label: `${labels[kind]}消息框`,
      description: "由宿主显示，关闭后记录返回的按钮 ID。",
      apis: [`message.${kind}`],
      run: () =>
        client.message[kind]({
          title: `实验室 · ${labels[kind]}`,
          content: "这是桌面 SDK 消息框测试。",
        }),
    })),
    {
      id: "message.question",
      label: "确认或取消",
      description: "question 返回布尔值，分别测试确认和取消。",
      apis: ["message.question"],
      run: () => client.message.question("是否确认本次实验？不会修改业务数据。"),
    },
    {
      id: "message.confirm",
      label: "自定义按钮与回调",
      description: "三种按钮样式；选择按钮后执行对应回调并记录结果。",
      apis: ["message.confirm"],
      run: () =>
        client.message.confirm({
          title: "自定义确认",
          content: "请选择一个按钮观察返回值及回调。",
          buttons: [
            {
              id: "cancel",
              label: "返回",
              variant: "secondary",
              autofocus: true,
              callback: () => record("message.callback", "event", "cancel"),
            },
            {
              id: "retry",
              label: "重试",
              variant: "primary",
              callback: () => record("message.callback", "event", "retry"),
            },
            {
              id: "discard",
              label: "舍弃",
              variant: "danger",
              callback: () => record("message.callback", "event", "discard"),
            },
          ],
        }),
    },
    {
      id: "message.show",
      label: "自定义消息内容",
      description: "通用 show 接口支持标题、正文、类型和按钮。",
      apis: ["message.show"],
      fields: [
        { key: "title", label: "标题", initial: "自定义消息", required: true },
        {
          key: "content",
          label: "正文",
          initial: "来自桌面实验室的消息",
          multiline: true,
          required: true,
        },
      ],
      run: (v) =>
        client.message.show({
          title: v.title,
          content: v.content!,
          type: "info",
          buttons: [{ id: "done", label: "完成", variant: "primary" }],
        }),
    },
    ...kinds.map((kind) => ({
      id: `tip.${kind}`,
      label: `${labels[kind]}轻提示`,
      description: "非阻塞宿主提示，不要求用户确认。",
      apis: [`tip.${kind}`],
      run: () => client.tip[kind](`桌面实验室：${labels[kind]}提示`),
    })),
    {
      id: "tip.show",
      label: "自定义轻提示",
      description: "测试无图标提示与显示时长。",
      apis: ["tip.show"],
      run: () =>
        client.tip.show({
          type: "info",
          content: "无图标，显示 2 秒",
          durationMs: 2000,
          icon: false,
        }),
    },
    {
      id: "message.queue",
      label: "消息排队",
      description: "同时请求两个消息框，宿主依次显示并分别返回。",
      apis: ["message.info", "message.success"],
      run: () =>
        Promise.all([
          client.message.info("队列消息 1 / 2"),
          client.message.success("队列消息 2 / 2"),
        ]),
    },
  ];
}
