import { createTranslator } from "@harbor/desktop-sdk";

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
    "zh-CN": "在 Harbor File 中挂载逻辑桶即可浏览文件",
    "en-US": "Mount buckets in Harbor File to browse files",
  },
  collapseNav: {
    "zh-CN": "收起导航",
    "en-US": "Collapse",
  },
  collapseNavLabel: {
    "zh-CN": "收起左侧导航栏",
    "en-US": "Collapse navigation rail",
  },
  expandNavLabel: {
    "zh-CN": "展开左侧导航栏",
    "en-US": "Expand navigation rail",
  },
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}
