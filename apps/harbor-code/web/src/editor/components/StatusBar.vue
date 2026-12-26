<script setup lang="ts">
import { useGitMenu } from "../helpers/gitMenu";
import { computed } from "vue";
import type { ProjectState } from "../helpers/useProjectChecking";
import { GitBranch, RefreshCw } from "lucide-vue-next";
import { formatByteSize, formatLanguageLabel } from "../definitions/constants";
import type { EditorTabItem } from "../definitions/types";

const menu = useGitMenu();
const props = defineProps<{
  currentRootPath: string;
  currentBranch: string | null;
  canWrite: boolean;
  checking: boolean;
  projectEnabled: boolean;
  projectState: ProjectState;
  syntaxMode: boolean;
  problems: number;
  activeTab: EditorTabItem | null;
  activeTabEditable: boolean;
}>();

const emit = defineEmits<{
  "toggle-line-ending": [];
  "toggle-check": [];
  "toggle-project": [];
  "refresh-project": [];
  "next-problem": [];
}>();
const languageLabel = computed(() => {
  const tab = props.activeTab;
  return formatLanguageLabel(
    tab?.relativePath.toLowerCase().endsWith(".vue") ? "vue" : tab?.language,
  );
});
const supportsChecking = computed(() => {
  const tab = props.activeTab;
  return (
    tab &&
    !tab.isBinary &&
    !tab.isTooLarge &&
    (props.syntaxMode ||
      ["javascript", "typescript", "vue"].includes(tab.language.toLowerCase()) ||
      tab.relativePath.toLowerCase().endsWith(".vue"))
  );
});
const supportsProject = computed(
  () =>
    supportsChecking.value &&
    (!props.syntaxMode ||
      props.activeTab?.language === "python" ||
      /\.cs$/i.test(props.activeTab?.relativePath ?? "")),
);
const projectTitle = computed(() =>
  props.projectEnabled
    ? props.projectState.detail + "。点击停止并释放依赖"
    : props.activeTab?.language === "python"
      ? "使用本地 Pyright 分析工作区中的 Python 导入，支持类型诊断、补全、悬停和 F12 跳转。最多 64 个文件、2 MiB，不启动解释器"
      : props.syntaxMode
        ? "使用本地 Roslyn 分析 C# 项目和引用，支持诊断、补全、悬停和 F12。最多 64 个文件、2 MiB，不执行构建或还原包"
        : "在当前工作区读取项目配置和脚本依赖，支持跨文件类型检查和 F12 定义跳转。最多 64 个文件、2 MiB，不执行项目代码",
);
const checkTitle = computed(() => {
  if (props.syntaxMode && props.projectEnabled) return "关闭语法检查时同时停止项目分析";
  if (props.syntaxMode)
    return "为当前 C# 或 Python 文件开启离线语法检查、成员补全和定义跳转，不执行代码";
  return props.projectEnabled
    ? "关闭类型检查时同时停止项目分析"
    : "本窗口已打开的 TS、JS 和 Vue 脚本使用离线类型检查，不加载项目依赖";
});
</script>

<template>
  <footer class="cs-statusbar" role="status" aria-label="编辑器状态栏">
    <div class="cs-statusbar-left">
      <span
        class="cs-status-item cs-status-branch"
        tabindex="0"
        @contextmenu="menu?.branch($event)"
        @keydown.shift.f10="menu?.branch($event)"
        :title="props.currentRootPath || '未打开工作区'"
      >
        <GitBranch :size="14" />
        <span>{{
          props.currentBranch || (props.currentRootPath ? "非 Git 目录" : "未选择工作区")
        }}</span>
      </span>

      <span
        v-if="props.currentRootPath"
        class="cs-status-item cs-status-root"
        :title="props.currentRootPath"
      >
        {{ props.currentRootPath }}
      </span>

      <span v-if="props.currentRootPath" class="cs-status-item">
        {{ props.canWrite ? "可读写" : "只读模式" }}
      </span>
    </div>

    <div v-if="props.activeTab" class="cs-statusbar-right cs-tabular">
      <button
        v-if="supportsChecking"
        class="cs-status-btn"
        type="button"
        :aria-pressed="props.checking"
        :title="checkTitle"
        @click="emit('toggle-check')"
      >
        {{ props.syntaxMode ? "语法检查" : "类型检查" }}{{ props.checking ? "开" : "关" }}
      </button>
      <button
        v-if="supportsProject"
        class="cs-status-btn"
        type="button"
        :aria-pressed="projectEnabled"
        :title="projectTitle"
        data-testid="project-check"
        @click="emit('toggle-project')"
      >
        项目分析{{ projectEnabled ? " · " + projectState.label : "关" }}
      </button>
      <button
        v-if="supportsProject && projectEnabled"
        class="cs-status-btn"
        type="button"
        title="重新读取配置与依赖"
        aria-label="重新读取配置与依赖"
        @click="emit('refresh-project')"
      >
        <RefreshCw :size="14" />
      </button>
      <button
        v-if="supportsChecking && props.checking && props.problems"
        class="cs-status-btn"
        type="button"
        title="定位当前文件的下一处错误或警告"
        @click="emit('next-problem')"
      >
        {{ props.problems }} 个问题
      </button>
      <span v-if="!props.activeTab.isBinary && !props.activeTab.isTooLarge" class="cs-status-item">
        行 {{ props.activeTab.cursor.lineNumber }}, 列 {{ props.activeTab.cursor.column }}
      </span>

      <button
        v-if="!props.activeTab.isBinary && !props.activeTab.isTooLarge"
        type="button"
        class="cs-status-btn"
        :disabled="!props.activeTabEditable"
        :title="props.activeTabEditable ? '点击切换 LF / CRLF 换行符' : '只读状态无法切换换行符'"
        @click="emit('toggle-line-ending')"
      >
        {{ props.activeTab.lineEnding.toUpperCase() }}
      </button>

      <span class="cs-status-item cs-status-size">{{
        formatByteSize(props.activeTab.sizeBytes)
      }}</span>
      <span class="cs-status-item">{{ languageLabel }}</span>
    </div>
  </footer>
</template>
