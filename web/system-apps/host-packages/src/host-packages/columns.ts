import type {
  DesktopAptSource,
  DesktopHostInstalledPackageItem,
  DesktopHostRepositoryPackageItem,
  DesktopHostUpgradablePackageItem,
} from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function installedPackageColumns(): Columns<DesktopHostInstalledPackageItem> {
  return [
    {
      field: "name",
      title: "软件包名",
      minWidth: 220,
      sortable: true,
      slots: { default: "name" },
    },
    {
      field: "version",
      title: "已安装版本",
      width: 190,
      sortable: true,
      slots: { default: "version" },
    },
    {
      field: "installedSizeBytes",
      title: "占用体积",
      width: 126,
      align: "right",
      sortable: true,
      slots: { default: "size" },
    },
    {
      field: "architecture",
      title: "架构",
      width: 96,
      slots: { default: "arch" },
    },
    {
      field: "status",
      title: "状态",
      width: 126,
      slots: { default: "status" },
    },
    {
      field: "summary",
      title: "功能简介",
      minWidth: 240,
      slots: { default: "summary" },
    },
    {
      field: "actions",
      title: "操作",
      width: 138,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export function upgradablePackageColumns(): Columns<DesktopHostUpgradablePackageItem> {
  return [
    {
      field: "name",
      title: "软件包名",
      minWidth: 210,
      slots: { default: "name" },
    },
    {
      field: "isSecurity",
      title: "补丁类型",
      width: 118,
      slots: { default: "security" },
    },
    {
      field: "currentVersion",
      title: "当前版本",
      width: 185,
      slots: { default: "currentVersion" },
    },
    {
      field: "candidateVersion",
      title: "候选新版本",
      width: 185,
      slots: { default: "candidateVersion" },
    },
    {
      field: "architecture",
      title: "架构",
      width: 94,
      slots: { default: "arch" },
    },
    {
      field: "repository",
      title: "来源套件 / 仓库",
      minWidth: 160,
      slots: { default: "repository" },
    },
    {
      field: "actions",
      title: "操作",
      width: 138,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export function repositoryPackageColumns(): Columns<DesktopHostRepositoryPackageItem> {
  return [
    {
      field: "name",
      title: "软件包名",
      minWidth: 210,
      slots: { default: "name" },
    },
    {
      field: "installed",
      title: "安装状态",
      width: 120,
      slots: { default: "installed" },
    },
    {
      field: "version",
      title: "版本",
      width: 190,
      slots: { default: "version" },
    },
    {
      field: "summary",
      title: "功能简介",
      minWidth: 280,
      slots: { default: "summary" },
    },
    {
      field: "actions",
      title: "操作",
      width: 146,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export function aptSourceColumns(): Columns<DesktopAptSource> {
  return [
    { field: "enabled", title: "状态", width: 90, slots: { default: "enabled" } },
    { field: "uri", title: "软件源地址", minWidth: 255 },
    { field: "suites", title: "发行套件", minWidth: 160 },
    { field: "components", title: "组件", minWidth: 128 },
    { field: "types", title: "类型", width: 112 },
    { field: "file", title: "配置文件", minWidth: 186 },
    { field: "signedBy", title: "签名密钥环", minWidth: 205 },
    { title: "操作", width: 162, fixed: "right", align: "right", slots: { default: "actions" } },
  ];
}
