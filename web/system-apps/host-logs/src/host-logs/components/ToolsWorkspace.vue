<script setup lang="ts">
import type { DesktopHostToolchainSnapshot } from "@mistyberry/desktop-sdk";
import FeedbackToast from "@mistyberry/desktop-sdk/ui/FeedbackToast.vue";
import { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import { Cpu, Layers, Monitor, RefreshCw, CircleCheck } from "lucide-vue-next";
import { computed, onMounted, shallowRef, ref } from "vue";
import { errorMessage, type LogsApi } from "../api";
import type { InstallTarget } from "../definitions/types";
import { timestamp } from "../journal";
import { copyPath, toolGroups, registrySummary } from "../tools";
import RegistryGrid from "./RegistryGrid.vue";

const props = defineProps<{ api: LogsApi }>();
const snapshot = shallowRef<DesktopHostToolchainSnapshot>();
const loading = ref(false);
const error = ref("");
const { notice, feedback, dismiss } = useToastFeedback();
const success = feedback("success");
const failure = feedback("error");
const groups = computed(() => toolGroups(snapshot.value?.toolchains ?? []));
const registries = computed(() => snapshot.value?.registries.map(registrySummary) ?? []);
const metrics = computed(() => {
  const data = snapshot.value;
  if (!data) return [];
  return [
    { icon: Monitor, title: "操作系统", value: data.osDescription },
    { icon: Layers, title: "内核版本", value: data.kernelVersion },
    { icon: Cpu, title: "架构", value: data.architecture },
    {
      icon: CircleCheck,
      title: "已就绪工具链",
      value: `${data.installedCount} / ${data.totalProbed}`,
    },
  ];
});

async function refresh() {
  loading.value = true;
  error.value = "";
  try {
    snapshot.value = await props.api.logs.toolchains();
  } catch (cause) {
    snapshot.value = undefined;
    error.value = errorMessage(cause, "工具链巡检失败");
  } finally {
    loading.value = false;
  }
}

async function copy(path: string) {
  try {
    await copyPath(path);
    success.value = "已复制可执行路径";
  } catch {
    failure.value = "无法访问剪贴板，请选择路径手动复制";
  }
}

async function open(target: InstallTarget) {
  try {
    await props.api.open(target);
  } catch (cause) {
    failure.value = errorMessage(cause, "无法打开应用");
  }
}

onMounted(refresh);
</script>

<template>
  <section class="tools" aria-label="开发工具链与包源" :aria-busy="loading">
    <Teleport defer to="#view-actions">
      <span v-if="snapshot" class="captured">采集于 {{ timestamp(snapshot.capturedAt) }}</span>
      <button type="button" class="button" :disabled="loading" @click="refresh">
        <RefreshCw :size="14" />{{ loading ? "巡检中…" : "刷新巡检" }}
      </button>
    </Teleport>
    <p v-if="error" class="error" role="alert">{{ error }}</p>
    <p v-else-if="!snapshot" class="empty" role="status">正在探测开发环境…</p>
    <template v-else>
      <div class="metrics">
        <article v-for="metric in metrics" :key="metric.title">
          <span><component :is="metric.icon" :size="16" />{{ metric.title }}</span>
          <strong>{{ metric.value }}</strong>
        </article>
      </div>
      <section v-for="[category, tools] in groups" :key="category">
        <h2>
          {{ category }} <small>{{ tools.length }}</small>
        </h2>
        <div class="tool-cards">
          <article v-for="tool in tools" :key="tool.id">
            <header>
              <strong>{{ tool.name }}</strong>
              <span v-if="tool.installed" class="badge success">已安装</span>
              <span v-else class="badge warning">未安装</span>
            </header>
            <template v-if="tool.installed">
              <code>{{ tool.version || "版本未知" }}</code>
              <code>{{ tool.executablePath || "未返回可执行路径" }}</code>
            </template>
            <p v-if="tool.hint">{{ tool.hint }}</p>
            <div class="table-row-actions">
              <button
                v-if="tool.installed && tool.executablePath"
                class="table-row-action"
                @click="copy(tool.executablePath)"
              >
                复制路径
              </button>
              <template v-if="!tool.installed">
                <button class="table-row-action" @click="open('host-packages')">
                  前往软件包管理
                </button>
                <button class="table-row-action" @click="open('host-terminal')">打开终端</button>
              </template>
            </div>
          </article>
        </div>
      </section>
      <h2>包源配置 <small>只读 · npm / pip / NuGet</small></h2>
      <RegistryGrid :registries="registries" />
    </template>
    <FeedbackToast :notice="notice" @dismiss="dismiss" />
  </section>
</template>
