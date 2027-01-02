import { desktopFrameworkStorage } from "@mistyberry/desktop-sdk";
import type { DesktopClient, LabAction, LabField } from "../definitions/types";
import { optionalInteger, parseBatch, parseJson, revision } from "../definitions/values";
import { checkStorage } from "./storageChecks";
const key: LabField = { key: "key", label: "键名", initial: "lab:draft", required: true };
const expected: LabField = {
  key: "revision",
  label: "期望版本（空为不校验，null 为仅新增）",
  initial: "",
};
export function storageActions(client: DesktopClient): LabAction[] {
  return [
    {
      id: "storage.status",
      label: "查看存储状态",
      description: "显示持久化后端、已用空间、配额和降级原因。",
      apis: ["storage.status"],
      run: () => client.storage.status(),
    },
    {
      id: "storage.get",
      label: "读取键值",
      description: "读取 JSON 值、版本号与过期时间；重开窗口后可验证持久化。",
      apis: ["storage.get"],
      fields: [key],
      run: (v) => client.storage.get(v.key!),
    },
    {
      id: "storage.set",
      label: "写入键值",
      description: "支持任意 JSON、TTL 和期望版本。版本不匹配会保留原值并返回冲突。",
      apis: ["storage.set"],
      fields: [
        key,
        {
          key: "value",
          label: "JSON 值",
          initial: '{"text":"你好，桌面"}',
          multiline: true,
          required: true,
        },
        expected,
        { key: "ttl", label: "TTL 毫秒（空为不过期）", initial: "" },
      ],
      run: (v) =>
        client.storage.set(v.key!, parseJson(v.value!), {
          expectedRevision: revision(v.revision!),
          ttlMs: optionalInteger(v.ttl!, "TTL") ?? null,
        }),
    },
    {
      id: "storage.remove",
      label: "删除键值",
      description: "可带版本校验，结果区分实际删除与键不存在。",
      apis: ["storage.remove"],
      fields: [key, expected],
      run: (v) => client.storage.remove(v.key!, { expectedRevision: revision(v.revision!) }),
    },
    {
      id: "storage.list",
      label: "列举存储",
      description: "按前缀与真实游标翻页；将结果 cursor 填入下一次请求。",
      apis: ["storage.list"],
      fields: [
        { key: "prefix", label: "前缀", initial: "lab:" },
        { key: "limit", label: "每页数量", initial: "10", required: true },
        { key: "cursor", label: "游标（空为第一页）", initial: "" },
      ],
      run: (v) =>
        client.storage.list({
          prefix: v.prefix,
          limit: optionalInteger(v.limit!, "每页数量"),
          cursor: v.cursor || undefined,
        }),
    },
    {
      id: "storage.batch",
      label: "执行原子批量",
      description: "在一个事务中执行 set/remove，任一版本冲突均不写入。",
      apis: ["storage.batch"],
      fields: [
        {
          key: "operations",
          label: "操作数组 JSON",
          initial:
            '[{"type":"set","key":"lab:batch:a","value":1},{"type":"set","key":"lab:batch:b","value":2}]',
          multiline: true,
          required: true,
        },
      ],
      run: (v) => client.storage.batch(parseBatch(v.operations!)),
    },
    {
      id: "storage.clear",
      label: "清空实验室存储",
      description: "清空当前账号、环境和实验室模块范围内的全部本地数据。",
      apis: ["storage.clear"],
      confirmation: "将删除本实验室的草稿、测试键和表格偏好。其他模块数据不受影响。",
      run: () => client.storage.clear(),
    },
    {
      id: "storage.check",
      label: "运行存储检查",
      description: "真实检查 JSON、冲突、事务回滚、分页、TTL 和重复删除，结束后清理本次生成的键。",
      apis: ["storage.get", "storage.set", "storage.batch", "storage.list", "storage.remove"],
      run: () => checkStorage(client.storage),
    },
    {
      id: "storage.framework",
      label: "检查框架存储绑定",
      description: "公共表格偏好使用当前客户端的存储，随客户端销毁自动解除绑定。",
      apis: ["desktopFrameworkStorage"],
      run: async () => ({
        boundToCurrentClient: desktopFrameworkStorage() === client.storage,
        status: await desktopFrameworkStorage()?.status(),
      }),
    },
  ];
}
