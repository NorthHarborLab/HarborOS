import { t } from "../i18n";
import type { ContainerRow } from "../stackProjects";
import type { RegistryReference } from "./types";
import type {
  DesktopHostDockerImageItem,
  DesktopHostDockerNetworkItem,
  DesktopHostDockerVolumeItem,
} from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export const containerFields = {
  get shortId() {
    return t("容器 ID");
  },
  get state() {
    return t("状态");
  },
  get image() {
    return t("映像");
  },
  get ports() {
    return t("端口");
  },
  cpuPercent: "CPU",
  get memoryUsageBytes() {
    return t("内存");
  },
  get createdAt() {
    return t("网络 / 创建时间");
  },
};
export const imageFields = {
  get tag() {
    return t("标签");
  },
  get shortId() {
    return t("映像 ID");
  },
  get createdAt() {
    return t("创建时间");
  },
  get sizeBytes() {
    return t("大小");
  },
};
const selectionColumn = {
  field: "__selection",
  width: 40,
  slots: { header: "selectAll", default: "selection" },
};
export function containerColumns(
  visible: string[],
  project: boolean,
  manage: boolean,
): Columns<ContainerRow> {
  const columns: Columns<ContainerRow> = [
    selectionColumn,
    {
      field: "name",
      title: t("名称"),
      minWidth: project ? 106 : 266,
      sortable: true,
      slots: { default: "container" },
    },
    { field: "shortId", title: t("容器 ID"), width: 128, slots: { default: "shortId" } },
    { field: "state", title: t("状态"), width: 102, sortable: true, slots: { default: "state" } },
    { field: "image", title: t("映像"), minWidth: 112, slots: { default: "image" } },
    { field: "ports", title: t("端口"), minWidth: 102, slots: { default: "ports" } },
    { field: "cpuPercent", title: "CPU", width: 94, sortable: true, slots: { default: "cpu" } },
    {
      field: "memoryUsageBytes",
      title: t("内存"),
      width: 108,
      sortable: true,
      slots: { default: "memory" },
    },
    {
      field: "createdAt",
      title: t("网络 / 创建时间"),
      width: 196,
      sortable: true,
      slots: { default: "networkCreated" },
    },
    {
      field: "__actions",
      title: t("操作"),
      width: manage ? (project ? 144 : 225) : 80,
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
  return columns.filter(
    (col) => !col.field || !(col.field in containerFields) || visible.includes(col.field),
  );
}

export type ImageRow = DesktopHostDockerImageItem & {
  name: string;
  tag: string;
  reference?: string;
};
export function imageColumns(visible: string[], manage: boolean): Columns<ImageRow> {
  const columns: Columns<ImageRow> = [
    selectionColumn,
    { field: "name", title: t("名称"), minWidth: 208, sortable: true, slots: { default: "name" } },
    { field: "tag", title: t("标签"), minWidth: 112, sortable: true },
    { field: "shortId", title: t("映像 ID"), minWidth: 126, slots: { default: "shortId" } },
    {
      field: "createdAt",
      title: t("创建时间"),
      minWidth: 112,
      sortable: true,
      slots: { default: "createdAt" },
    },
    {
      field: "sizeBytes",
      title: t("大小"),
      minWidth: 108,
      sortable: true,
      slots: { default: "size" },
    },
    {
      field: "__actions",
      title: t("操作"),
      width: manage ? 165 : 80,
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
  return columns.filter(
    (col) => !col.field || !(col.field in imageFields) || visible.includes(col.field),
  );
}

export function networkColumns(): Columns<DesktopHostDockerNetworkItem> {
  return [
    {
      field: "name",
      title: t("网络名称"),
      minWidth: 210,
      slots: { default: "name" },
    },
    {
      field: "shortId",
      title: t("网络 ID"),
      width: 130,
      slots: { default: "shortId" },
    },
    {
      field: "driver",
      title: t("驱动 / 作用域"),
      width: 150,
      slots: { default: "driver" },
    },
    {
      field: "subnet",
      title: t("子网 (Subnet)"),
      minWidth: 165,
      slots: { default: "subnet" },
    },
    {
      field: "gateway",
      title: t("网关 (Gateway)"),
      minWidth: 145,
      slots: { default: "gateway" },
    },
    {
      field: "containersCount",
      title: t("接入容器数"),
      width: 116,
      align: "right",
      slots: { default: "containers" },
    },
  ];
}

export function volumeColumns(): Columns<DesktopHostDockerVolumeItem> {
  return [
    {
      field: "name",
      title: t("数据卷名称"),
      minWidth: 230,
      slots: { default: "name" },
    },
    {
      field: "driver",
      title: t("驱动 / 作用域"),
      width: 140,
      slots: { default: "driver" },
    },
    {
      field: "sizeBytes",
      title: t("占用空间"),
      width: 122,
      align: "right",
      slots: { default: "size" },
    },
    {
      field: "containersCount",
      title: t("引用计数"),
      width: 104,
      align: "right",
      slots: { default: "containers" },
    },
    {
      field: "mountpoint",
      title: t("宿主机挂载路径"),
      minWidth: 270,
      slots: { default: "mountpoint" },
    },
    {
      field: "createdAt",
      title: t("创建时间"),
      width: 168,
      align: "right",
      slots: { default: "createdAt" },
    },
  ];
}

export function registryColumns(canManage: boolean): Columns<RegistryReference> {
  const columns: Columns<RegistryReference> = [
    { field: "repository", title: t("仓库名称"), minWidth: 200, slots: { default: "repository" } },
    { field: "registry", title: t("仓库地址"), minWidth: 160 },
    { field: "version", title: t("标签 / 摘要"), minWidth: 130 },
    {
      field: "sizeBytes",
      title: t("本地大小"),
      width: 110,
      align: "right",
      slots: { default: "size" },
    },
  ];
  if (canManage)
    columns.push({
      field: "__actions",
      title: t("操作"),
      width: 92,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    });
  return columns;
}
