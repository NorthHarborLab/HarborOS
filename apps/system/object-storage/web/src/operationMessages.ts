import { createTranslator } from "@mistyberry/desktop-sdk";

const messages = {
  bucketCreated: {
    "zh-CN": "逻辑桶已创建，并已自动为您授予完全控制权限",
    "en-US": "Created the bucket and granted you full control",
  },
  bucketUpdated: {
    "zh-CN": "逻辑桶配置已更新",
    "en-US": "Updated bucket settings",
  },
  bucketGrants: {
    "zh-CN": "逻辑桶用户权限已保存",
    "en-US": "Saved user permissions for this bucket",
  },
  providerCreated: {
    "zh-CN": "存储供应商已创建",
    "en-US": "Storage provider created",
  },
  providerUpdated: {
    "zh-CN": "存储供应商配置已更新",
    "en-US": "Storage provider settings updated",
  },
  connected: {
    "zh-CN": "供应商「{0}」连通性测试通过",
    "en-US": "Connection test passed for {0}",
  },
  bucketDeleted: {
    "zh-CN": "已删除逻辑桶「{0}」",
    "en-US": "Deleted bucket {0}",
  },
  providerDeleted: {
    "zh-CN": "已删除供应商「{0}」",
    "en-US": "Deleted provider {0}",
  },
  navRailLabel: {
    "zh-CN": "对象存储导航栏",
    "en-US": "Object storage navigation",
  },
  tabListLabel: {
    "zh-CN": "对象存储视图切换",
    "en-US": "Object storage views",
  },
  tabBuckets: {
    "zh-CN": "逻辑桶与权限",
    "en-US": "Buckets & ACL",
  },
  tabProviders: {
    "zh-CN": "存储供应商",
    "en-US": "Storage Providers",
  },
  mountHint: {
    "zh-CN": "在 MistyBerry File 中挂载逻辑桶即可浏览文件",
    "en-US": "Mount buckets in MistyBerry File to browse files",
  },
  settingsLabel: {
    "zh-CN": "缓存与清理设置",
    "en-US": "Cache & Cleanup Settings",
  },
  noAccessTitle: {
    "zh-CN": "暂无对象存储访问权限",
    "en-US": "No Object Storage Access",
  },
  noAccessDescription: {
    "zh-CN": "当前账号没有查看对象存储逻辑桶或存储供应商的权限",
    "en-US": "Your account does not have permission to view storage buckets or providers",
  },
  initFailed: {
    "zh-CN": "初始化对象存储应用失败",
    "en-US": "Failed to initialize Object Storage",
  },
  loadFailed: {
    "zh-CN": "加载对象存储列表失败",
    "en-US": "Failed to load object storage items",
  },
  bucketCreateFailed: {
    "zh-CN": "创建逻辑桶失败",
    "en-US": "Failed to create bucket",
  },
  bucketUpdateFailed: {
    "zh-CN": "更新逻辑桶失败",
    "en-US": "Failed to update bucket",
  },
  aclLoadFailed: {
    "zh-CN": "加载逻辑桶权限失败",
    "en-US": "Failed to load bucket permissions",
  },
  aclSaveFailed: {
    "zh-CN": "保存逻辑桶权限失败",
    "en-US": "Failed to save bucket permissions",
  },
  providerCreateFailed: {
    "zh-CN": "创建存储供应商失败",
    "en-US": "Failed to create storage provider",
  },
  providerUpdateFailed: {
    "zh-CN": "更新存储供应商失败",
    "en-US": "Failed to update storage provider",
  },
  providerTestFailed: {
    "zh-CN": "连接测试失败",
    "en-US": "Connection test failed",
  },
  deleteBucketTitle: {
    "zh-CN": "删除逻辑桶",
    "en-US": "Delete Bucket",
  },
  deleteProviderTitle: {
    "zh-CN": "删除存储供应商",
    "en-US": "Delete Storage Provider",
  },
  deleteConfirmContent: {
    "zh-CN": "确认删除「{0}」？该操作不可恢复。",
    "en-US": 'Delete "{0}"? This action cannot be undone.',
  },
  confirmDeleteBtn: {
    "zh-CN": "确认删除",
    "en-US": "Delete",
  },
  cancelBtn: {
    "zh-CN": "取消",
    "en-US": "Cancel",
  },
  deleteFailed: {
    "zh-CN": "删除失败",
    "en-US": "Delete failed",
  },
  settingsLoadFailed: {
    "zh-CN": "加载对象存储设置失败",
    "en-US": "Failed to load object storage settings",
  },
  cacheCleared: {
    "zh-CN": "已清空 {0} 个缓存对象，释放 {1}",
    "en-US": "Cleared {0} cached objects ({1} freed)",
  },
  cacheClearFailed: {
    "zh-CN": "清空只读缓存失败",
    "en-US": "Failed to clear read-only cache",
  },
  policySaved: {
    "zh-CN": "对象存储后台清理策略已保存",
    "en-US": "Saved background maintenance policy",
  },
  policySaveFailed: {
    "zh-CN": "保存清理策略失败",
    "en-US": "Failed to save maintenance policy",
  },
  createBucketBtn: {
    "zh-CN": "新建逻辑桶",
    "en-US": "New Bucket",
  },
  searchBucketsPlaceholder: {
    "zh-CN": "搜索桶名称、代码或用途…",
    "en-US": "Search bucket name, key or description…",
  },
  searchBucketsAria: {
    "zh-CN": "搜索逻辑桶",
    "en-US": "Search buckets",
  },
  clearSearchAria: {
    "zh-CN": "清空搜索",
    "en-US": "Clear search",
  },
  refreshBtn: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  actionPermissions: {
    "zh-CN": "权限",
    "en-US": "Permissions",
  },
  actionEdit: {
    "zh-CN": "编辑",
    "en-US": "Edit",
  },
  actionDelete: {
    "zh-CN": "删除",
    "en-US": "Delete",
  },
  actionTest: {
    "zh-CN": "测试",
    "en-US": "Test",
  },
  actionTesting: {
    "zh-CN": "测试中",
    "en-US": "Testing",
  },
  createProviderBtn: {
    "zh-CN": "新增供应商",
    "en-US": "New Provider",
  },
  searchProvidersPlaceholder: {
    "zh-CN": "搜索供应商名称、代码或物理桶…",
    "en-US": "Search provider name, key or bucket…",
  },
  searchProvidersAria: {
    "zh-CN": "搜索存储供应商",
    "en-US": "Search storage providers",
  },
  peopleCount: {
    "zh-CN": "{0} 人",
    "en-US": "{0} users",
  },
  backupAllowed: {
    "zh-CN": "允许",
    "en-US": "Allowed",
  },
  backupDisabled: {
    "zh-CN": "关闭",
    "en-US": "Disabled",
  },
  localNoCredentials: {
    "zh-CN": "本地免凭据",
    "en-US": "Local (no credentials)",
  },
  unboundSecret: {
    "zh-CN": "未绑定密钥",
    "en-US": "No secret",
  },
};
const translate = createTranslator(messages);

export type OperationMessageKey = keyof typeof messages;

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: OperationMessageKey, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}
