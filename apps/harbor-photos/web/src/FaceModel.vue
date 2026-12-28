<script setup lang="ts">
import { ref } from "vue";
import { request, useLibrary } from "./library";
type Profile = { detector: "tiny" | "ssd"; revision: number; enabled: boolean; paused: boolean };
const t = useLibrary().t;
const model = ref<Profile>();
const busy = ref(false),
  failed = ref(false);
async function change(next?: string) {
  if (busy.value) return;
  failed.value = false;
  busy.value = true;
  try {
    model.value = JSON.parse(
      next
        ? await request("/face-model", "POST", { detector: next, revision: model.value?.revision })
        : await request("/face-model"),
    );
  } catch {
    failed.value = true;
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <details @toggle="($event.target as HTMLDetailsElement).open && change()">
    <summary>{{ t("检测模型与后台状态", "Detector and background status") }}</summary>
    <p v-if="failed" role="alert">
      {{
        t(
          "设置已变化或暂不可用。关闭本面板后重新打开可刷新。",
          "Settings unavailable or changed. Reopen this panel to refresh.",
        )
      }}
    </p>
    <p v-if="busy">{{ t("正在核对配置…", "Checking settings…") }}</p>
    <template v-else-if="model">
      <p>
        <strong>{{ model.detector === "tiny" ? "Tiny Face Detector" : "SSD MobileNet v1" }}</strong>
        · face-api 1.7.15 · CPU ·
        {{
          !model.enabled
            ? t("后台人物识别已关闭", "Background face analysis off")
            : model.paused
              ? t("已暂停", "Paused")
              : t("已启用后台人物识别", "Background face analysis on")
        }}
      </p>
      <p>
        {{
          t(
            "SSD 试用版会按需载入额外权重，耗时较长。切换只影响后续检测，保留原有标注和确认记录。补检请在查看照片时选择重检。后台开关位于“后台索引与缓存”。",
            "SSD is experimental. It loads extra weights on demand and takes longer. Switching affects future detection and preserves previous edits. Rescan from a photo. Background analysis is controlled in indexing settings.",
          )
        }}
      </p>
      <button v-if="model.detector === 'tiny'" @click="change('ssd')">
        {{ t("试用 SSD MobileNet v1", "Try SSD MobileNet v1") }}
      </button>
      <button v-else @click="change('tiny')">
        {{ t("回退至 Tiny Face Detector", "Roll back to Tiny Face Detector") }}
      </button>
    </template>
  </details>
</template>
<style scoped>
details {
  margin-block: 8px;
  padding: 10px;
  border-radius: 6px;
  background: var(--fill-subtle);
}
summary {
  cursor: pointer;
}
details p {
  overflow-wrap: anywhere;
  color: var(--text-muted);
  margin: 6px 0;
}
</style>
