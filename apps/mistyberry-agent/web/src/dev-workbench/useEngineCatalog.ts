import type { AgentCatalog } from "./helpers/engineRoutes";
import { tAgent } from "./agentLocale";
import type { DesktopDevEngineCatalog, DesktopDevEngineKind } from "@mistyberry/desktop-sdk";
import { computed, ref, shallowRef, watch, type Ref } from "vue";
import type { ComposerParameters } from "./definitions/types";

export function useEngineCatalog(
  workspace: () => string | undefined,
  canExecute: Ref<boolean>,
  params: Ref<ComposerParameters>,
  discover: (
    workspaceId: string,
    engine: DesktopDevEngineKind,
    refresh?: boolean,
  ) => Promise<DesktopDevEngineCatalog>,
) {
  const catalog = shallowRef<AgentCatalog>();
  const loading = ref(false);
  const error = ref("");
  const refreshKey = ref(0);
  let forceNext = false;
  const selected = computed(() =>
    catalog.value?.models.find((model) =>
      params.value.model
        ? model.id === params.value.model
        : params.value.engine !== "custom" && model.isDefault,
    ),
  );

  watch(
    [workspace, () => params.value.engine, canExecute, refreshKey],
    async ([id, engine, enabled], _, onCleanup) => {
      let current = true;
      onCleanup(() => {
        current = false;
      });
      catalog.value = undefined;
      error.value = "";
      loading.value = !!id && enabled;
      if (!id || !enabled) {
        forceNext = false;
        return;
      }
      const isManual = forceNext;
      forceNext = false;
      try {
        const result = isManual ? await discover(id, engine, true) : await discover(id, engine);
        if (!current) return;
        if (result.engine !== engine) throw new Error("引擎目录与所选引擎不符");
        catalog.value = result;
      } catch (reason) {
        if (current)
          error.value =
            reason instanceof Error ? reason.message : "引擎目录不可用，请检查本机登录状态";
      } finally {
        if (current) loading.value = false;
      }
    },
    { immediate: true, flush: "sync" },
  );

  const issue = computed(() => {
    const custom = params.value.engine === "custom";
    if (custom && !params.value.apiMode)
      return tAgent(
        "请新建会话并选择 API 直连或编程助手",
        "Start a new session and choose Direct API or coding assistant",
      );
    if (
      params.value.apiMode === "direct" &&
      (params.value.workspaceTools || params.value.mode !== "plan")
    )
      return tAgent("API 直连不授权工作区工具", "Direct API does not authorize workspace tools");
    if (params.value.projectKey) return custom ? "自定义 AI 不使用项目密钥" : "";
    if (loading.value) return custom ? "正在读取 AI 场景…" : "正在读取本机引擎…";
    if (!catalog.value) return error.value || "请刷新引擎目录";
    if (catalog.value.loginRequired)
      return tAgent(
        "请在 AI 配置中检查本机登录，然后刷新目录",
        "Check local sign-in in AI settings, then refresh the catalog",
      );
    if (custom && catalog.value.quotas.some((q) => q.remainingPercent === 0))
      return "今日额度不足或费用待结算，请核对后刷新";
    if (custom && !params.value.model)
      return tAgent("请选择接收消息的 API 模型", "Choose an API model for this message");
    if (custom && !selected.value) return "模型或策略已变化，请重新选择或新建会话";
    if (!selected.value) return "当前模型不可用，请重新选择";
    if (custom && params.value.mode === "sandbox" && !params.value.workspaceTools)
      return "请重新确认本轮隔离任务授权";
    if (custom && params.value.mode === "accept-edits" && !params.value.workspaceTools)
      return "请重新确认本轮编辑权限";
    if (params.value.workspaceTools && (!custom || !selected.value.workspaceTools))
      return "当前模型不支持工作区工具";
    if (!catalog.value.modes.includes(params.value.mode)) return "请重新选择执行模式";
    const { efforts, serviceTiers } = selected.value;
    if (efforts.length && !efforts.includes(params.value.effort)) return "请重新选择推理强度";
    if (params.value.serviceTier && !serviceTiers.includes(params.value.serviceTier))
      return "请重新选择加速档";
    return "";
  });
  return {
    catalog,
    loading,
    issue,
    selected,
    refresh: () => {
      forceNext = true;
      refreshKey.value++;
    },
  };
}
