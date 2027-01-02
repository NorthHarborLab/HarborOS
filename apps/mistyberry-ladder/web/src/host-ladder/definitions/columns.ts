import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { createTranslator } from "@mistyberry/desktop-sdk/ui/locale";
import type { Application } from "./types";

export const appText = createTranslator({
  name: { "zh-CN": "系统应用", "en-US": "Application" },
  status: { "zh-CN": "状态", "en-US": "Status" },
  binding: { "zh-CN": "出站策略", "en-US": "Policy" },
  actual: { "zh-CN": "实际出口", "en-US": "Active exit" },
  count: { "zh-CN": "连接数", "en-US": "Conns." },
  delay: { "zh-CN": "延迟", "en-US": "Latency" },
  traffic: { "zh-CN": "累计流量", "en-US": "Total traffic" },
  down: { "zh-CN": "下载", "en-US": "Download" },
  up: { "zh-CN": "上传", "en-US": "Upload" },
  rate: { "zh-CN": "下载速率", "en-US": "Download speed" },
});

export function appColumns(): NonNullable<VxeTableGridOptions<Application>["columns"]> {
  return [
    { field: "name", title: appText("name"), minWidth: 190, slots: { default: "name" } },
    { field: "processes", title: appText("status"), width: 94, slots: { default: "status" } },
    { field: "binding", title: appText("binding"), minWidth: 104, slots: { default: "binding" } },
    { field: "actual", title: appText("actual"), minWidth: 132, slots: { default: "actual" } },
    { field: "count", title: appText("count"), width: 74, align: "right" },
    { title: appText("delay"), width: 84, align: "right", slots: { default: "delay" } },
    {
      field: "total",
      title: appText("traffic"),
      minWidth: 148,
      align: "right",
      sortable: true,
      slots: { default: "traffic" },
    },
    { field: "rate", title: appText("rate"), minWidth: 168, slots: { default: "rate" } },
  ];
}
