import { applyTheme } from "@mistyberry/desktop-sdk/ui/theme";
import type { DesktopClient, LabAction } from "../definitions/types";
export function contextActions(client: DesktopClient): LabAction[] {
  return [
    {
      id: "theme.get",
      label: "读取宿主主题",
      description: "显示当前模式与强调色；在桌面设置切换主题可观察实时同步。",
      apis: ["theme.get", "theme.subscribe", "bindModuleTheme"],
      run: () => client.theme.get(),
    },
    {
      id: "theme.preview",
      label: "预览相反主题",
      description: "仅改变实验室的主题，下一次宿主主题事件会重新同步。",
      apis: ["applyTheme"],
      run: async () => {
        const theme = await client.theme.get();
        const preview = {
          ...theme,
          mode: theme.mode === "dark" ? ("light" as const) : ("dark" as const),
        };
        applyTheme(preview);
        return preview;
      },
    },
    {
      id: "theme.restore",
      label: "恢复宿主主题",
      description: "立即恢复与桌面一致的主题色。",
      apis: ["theme.get", "applyTheme"],
      run: async () => {
        const theme = await client.theme.get();
        applyTheme(theme);
        return theme;
      },
    },
    {
      id: "permissions.can",
      label: "查询权限",
      description: "返回当前账号对资源动作的实际授权，不会修改权限。",
      apis: ["permissions.can"],
      fields: [
        { key: "resource", label: "资源", initial: "desktop.package", required: true },
        { key: "action", label: "动作", initial: "read", required: true },
      ],
      run: (v) => client.permissions.can(v.resource!, v.action!),
    },
    {
      id: "resourceQueries.schema",
      label: "读取查询结构",
      description: "获取资源允许的筛选、排序和字段结构；无权限或未支持时显示真实结果。",
      apis: ["resourceQueries.schema"],
      fields: [
        { key: "resource", label: "资源", initial: "config.parameter", required: true },
        { key: "action", label: "动作", initial: "read", required: true },
      ],
      run: (v) => client.resourceQueries.schema(v.resource!, v.action!),
    },
    {
      id: "profile.get",
      label: "读取本人资料",
      description: "只读取当前登录者的基本资料。",
      apis: ["profile.get"],
      run: () => client.profile.get(),
    },
    {
      id: "profile.canEdit",
      label: "检查资料编辑能力",
      description: "同时受模块声明和当前账号授权控制。",
      apis: ["profile.canEdit"],
      run: () => client.profile.canEdit(),
    },
    {
      id: "profile.update",
      label: "更新本人显示名称",
      description: "真实保存显示名称，保存后重新读取以验证持久结果。",
      apis: ["profile.canEdit", "profile.update", "profile.get"],
      confirmation: "这会修改当前账号的显示名称。可再次执行恢复原名称。",
      fields: [{ key: "name", label: "显示名称", initial: "", required: true }],
      run: async (v) => {
        if (!(await client.profile.canEdit())) throw new Error("当前账号不允许编辑个人资料");
        await client.profile.update(v.name!);
        return client.profile.get();
      },
    },
    {
      id: "systemStatus.get",
      label: "读取服务状态",
      description: "通过宿主读取网关和服务状态。",
      apis: ["systemStatus.get"],
      run: () => client.systemStatus.get(),
    },
  ];
}
