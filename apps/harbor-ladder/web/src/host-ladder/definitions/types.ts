import type { createDesktopClient, LadderApp } from "@harbor/desktop-sdk";
import type { navigation } from "./constants";
export type Client = ReturnType<typeof createDesktopClient>;
export type Page = (typeof navigation)[number]["name"] | "设置";
export interface Application extends LadderApp {
  binding: string;
  actual: string[];
  count: number;
  rate: number;
  trend: number[];
}
export interface Choice {
  value: string;
  label: string;
}
export interface Point {
  down: number;
  up: number;
}
export type Editor =
  | "添加应用"
  | "更改出口"
  | "导入节点"
  | "添加订阅"
  | "编辑规则集"
  | "配置 DNS"
  | "解析规则"
  | "选择预设"
  | "编辑策略"
  | "代理组"
  | "网络设置"
  | "发布配置"
  | "移除"
  | "暂停代理"
  | "断开连接";
