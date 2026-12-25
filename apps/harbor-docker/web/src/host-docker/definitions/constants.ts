import { t } from "../i18n";
import {
  Box,
  Cloud,
  FolderSearch,
  Layers,
  List,
  Network,
  PanelsTopLeft,
  type LucideIcon,
} from "lucide-vue-next";
import type {
  DesktopHostDockerContainerAction,
  DesktopHostDockerContainerSortField,
  DesktopHostDockerPruneTarget,
  DesktopHostDockerStackAction,
} from "@harbor/desktop-sdk";
import type {
  ContainerActionMeta,
  DockerHostTargetOption,
  DockerWorkspaceTab,
  PruneTargetMeta,
  StackActionMeta,
} from "./types";

export const DOCKER_SECTIONS = [
  {
    id: "overview",
    get label() {
      return t("总览");
    },
    icon: PanelsTopLeft,
  },
  {
    id: "stacks",
    get label() {
      return t("项目");
    },
    icon: Layers,
  },
  {
    id: "containers",
    get label() {
      return t("容器");
    },
    icon: Box,
  },
  {
    id: "images",
    get label() {
      return t("映像");
    },
    icon: Cloud,
  },
  {
    id: "registry",
    get label() {
      return t("镜像仓库");
    },
    icon: FolderSearch,
  },
  {
    id: "networks-volumes",
    get label() {
      return t("网络");
    },
    icon: Network,
  },
  {
    id: "logs",
    get label() {
      return t("日志");
    },
    icon: List,
  },
] as const satisfies ReadonlyArray<{ id: DockerWorkspaceTab; label: string; icon: LucideIcon }>;

export const DOCKER_HOST_TARGETS: readonly DockerHostTargetOption[] = [
  {
    id: "local-unix-socket",
    get label() {
      return t("本机 (/var/run/docker.sock)");
    },
    endpoint: "unix:///var/run/docker.sock",
    kind: "local",
  },
  {
    id: "remote-ssh-reserved",
    get label() {
      return t("远程 Docker 节点（预留 SSH 隧道扩展）");
    },
    endpoint: "ssh://remote-docker-host",
    kind: "remote",
    disabled: true,
  },
];

export const CONTAINER_SORT_OPTIONS: ReadonlyArray<{
  field: DesktopHostDockerContainerSortField;
  label: string;
}> = [
  {
    field: "name",
    get label() {
      return t("按名称");
    },
  },
  {
    field: "state",
    get label() {
      return t("按运行状态");
    },
  },
  {
    field: "cpu",
    get label() {
      return t("按 CPU 使用率");
    },
  },
  {
    field: "memory",
    get label() {
      return t("按内存占用");
    },
  },
  {
    field: "created",
    get label() {
      return t("按创建时间");
    },
  },
];

export const CONTAINER_ACTION_META: Readonly<
  Record<DesktopHostDockerContainerAction, ContainerActionMeta>
> = {
  start: {
    action: "start",
    get label() {
      return t("启动");
    },
    danger: false,
    requiresConfirm: false,
  },
  stop: {
    action: "stop",
    get label() {
      return t("停止");
    },
    danger: true,
    requiresConfirm: true,
  },
  restart: {
    action: "restart",
    get label() {
      return t("重启");
    },
    danger: false,
    requiresConfirm: true,
  },
  pause: {
    action: "pause",
    get label() {
      return t("暂停");
    },
    danger: false,
    requiresConfirm: false,
  },
  unpause: {
    action: "unpause",
    get label() {
      return t("恢复");
    },
    danger: false,
    requiresConfirm: false,
  },
  remove: {
    action: "remove",
    get label() {
      return t("删除");
    },
    danger: true,
    requiresConfirm: true,
  },
};

export const STACK_ACTION_META: Readonly<Record<DesktopHostDockerStackAction, StackActionMeta>> = {
  up: {
    action: "up",
    get label() {
      return t("启动部署");
    },
    commandHint: "up -d",
    danger: false,
  },
  down: {
    action: "down",
    get label() {
      return t("停止并移除");
    },
    commandHint: "down",
    danger: true,
  },
  pull: {
    action: "pull",
    get label() {
      return t("拉取镜像");
    },
    commandHint: "pull",
    danger: false,
  },
  restart: {
    action: "restart",
    get label() {
      return t("重启服务");
    },
    commandHint: "restart",
    danger: false,
  },
  start: {
    action: "start",
    get label() {
      return t("启动容器");
    },
    commandHint: "start",
    danger: false,
  },
  stop: {
    action: "stop",
    get label() {
      return t("停止容器");
    },
    commandHint: "stop",
    danger: true,
  },
};

export const PRUNE_TARGET_OPTIONS: readonly PruneTargetMeta[] = [
  {
    target: "containers",
    get label() {
      return t("已停止的容器 (Containers)");
    },
    get description() {
      return t("清理全部处于 Exited / Created 闲置状态的容器读写层，不影响正在运行的容器。");
    },
    danger: false,
  },
  {
    target: "images",
    get label() {
      return t("悬空无标签镜像 (Dangling Images)");
    },
    get description() {
      return t("清理未被任何容器引用且无标签（<none>:<none>）的中间镜像层。");
    },
    danger: false,
  },
  {
    target: "networks",
    get label() {
      return t("未使用的自定义网络 (Networks)");
    },
    get description() {
      return t("移除当前没有任何容器挂载的自定义网络，保留 bridge / host / none 内置网络。");
    },
    danger: false,
  },
  {
    target: "build-cache",
    get label() {
      return t("构建缓存 (Build Cache)");
    },
    get description() {
      return t("回收未使用的构建缓存。");
    },
    danger: false,
  },
  {
    target: "volumes",
    get label() {
      return t("未使用的数据卷 (Volumes)");
    },
    get description() {
      return t("永久删除当前未被任何容器挂载的匿名与具名数据卷，存储数据不可恢复。");
    },
    danger: true,
  },
  {
    target: "system",
    get label() {
      return t("全局闲置系统资源 (System Prune)");
    },
    get description() {
      return t("一次性清理已停止容器、未使用自定义网络、悬空镜像与构建缓存。");
    },
    danger: true,
  },
];

export const PRUNE_TARGET_MAP: Readonly<Record<DesktopHostDockerPruneTarget, PruneTargetMeta>> =
  Object.fromEntries(PRUNE_TARGET_OPTIONS.map((item) => [item.target, item])) as Record<
    DesktopHostDockerPruneTarget,
    PruneTargetMeta
  >;

export const LOG_TAIL_OPTIONS = [100, 200, 500, 1000] as const;

export const CONTAINER_EXEC_SHELLS = ["/bin/sh", "/bin/bash"] as const;

export const DEFAULT_COMPOSE_TEMPLATE = `services:
  app:
    image: nginx:stable-alpine
    restart: unless-stopped
    ports:
      - "8088:80"
`;
