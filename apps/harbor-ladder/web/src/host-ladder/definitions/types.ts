import type { createDesktopClient, LadderApp } from "@mistyberry/desktop-sdk";
import type { navigation } from "./constants";
export type Client = ReturnType<typeof createDesktopClient>;
export type Page = (typeof navigation)[number]["name"] | "设置";
export interface TrafficCounter {
  download: number;
  upload: number;
}
export interface TrafficUsage {
  updated: number;
  nodes: Record<string, TrafficCounter>;
  apps: Record<string, TrafficCounter>;
}
export interface Application extends LadderApp {
  rowKey?: string;
  binding: string;
  actual: string[];
  count: number;
  rate: number;
  trend: number[];
  download: number;
  upload: number;
  total: number;
}
export interface Choice {
  value: string;
  label: string;
}
export interface Rates {
  down: number;
  up: number;
}
export interface RouteRate extends Rates {
  path: string;
  outbound: string;
}
export interface Point extends Rates {
  at: number;
  routes?: RouteRate[];
}
export type Editor =
  | "添加应用"
  | "更改出口"
  | "导入节点"
  | "节点别名"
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
