<script setup lang="ts">
import { copyTextToClipboard, clipboardMessage } from "@harbor/desktop-sdk";
import { computed, ref, watch } from "vue";
import { Copy } from "lucide-vue-next";
import type { DesktopHostGateway, DesktopHostGatewayConfigPreview } from "@harbor/desktop-sdk";
import { gatewayError } from "../api";
import { engines } from "../definitions/constants";
import type { Engine, Overview } from "../definitions/types";

const props = defineProps<{
  api: DesktopHostGateway;
  engine: Engine;
  overview: Overview;
  siteId?: string;
  busy: boolean;
}>();
const emit = defineEmits<{
  select: [engine: Engine];
  copied: [message: string];
  error: [message: string];
}>();
const preview = ref<DesktopHostGatewayConfigPreview>();
const failure = ref("");
const site = computed(() => props.overview.sites.find((item) => item.id === props.siteId));

watch(
  [() => props.engine, () => props.overview],
  async ([engine], _, cleanup) => {
    let current = true;
    cleanup(() => {
      current = false;
    });
    preview.value = undefined;
    failure.value = "";
    try {
      const result = await props.api.renderConfig(engine);
      if (current) preview.value = result;
    } catch (error) {
      if (current) failure.value = gatewayError(error);
    }
  },
  { immediate: true },
);

async function copy(text: string, label: string) {
  try {
    if (!(await copyTextToClipboard(text))) {
      window.alert(clipboardMessage("copyFailed"));
      return;
    }
    emit("copied", label + "已复制");
  } catch {
    // 部分桌面 iframe 不允许异步剪贴板写入。
    const field = document.createElement("textarea");
    field.value = text;
    field.className = "clipboard";
    document.body.append(field);
    try {
      field.select();
      if (!document.execCommand("copy")) throw new Error();
      emit("copied", label + "已复制");
    } catch {
      emit("error", "浏览器未允许复制，请手动选择文本复制");
    } finally {
      field.remove();
    }
  }
}
</script>
<template>
  <section class="preview">
    <div class="line">
      <div class="switcher" aria-label="配置引擎">
        <button
          v-for="(label, id) in engines"
          :key="id"
          class="button"
          type="button"
          :aria-pressed="engine === id"
          :disabled="busy"
          @click="emit('select', id)"
        >
          {{ label }}
        </button>
      </div>
      <span v-if="preview">已启用 {{ preview.activeSiteCount }} 个站点</span>
      <button
        v-if="preview"
        class="button push"
        type="button"
        @click="copy(preview.content, '配置')"
      >
        <Copy :size="14" />复制配置
      </button>
    </div>
    <div v-if="site" class="hint">
      {{ site.name }} · {{ site.domain }}:{{ site.listenPort }} ·
      {{ site.enabled ? "以下为全部已启用站点的配置" : "此站点已停用，不包含在以下配置中" }}
    </div>
    <template v-if="preview">
      <div class="line">
        <span>目标路径</span>
        <code>{{ preview.configFileTarget }}</code>
        <button class="button push" type="button" @click="copy(preview.configFileTarget, '路径')">
          <Copy :size="14" />复制路径
        </button>
      </div>
      <pre tabindex="0">{{ preview.content }}</pre>
    </template>
    <p v-else-if="failure" class="error" role="alert">{{ failure }}</p>
    <p v-else role="status">正在生成配置…</p>
  </section>
</template>
