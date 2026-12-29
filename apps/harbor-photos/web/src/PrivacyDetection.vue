<script setup lang="ts">
import { computed, ref } from "vue";
import { Film, ScanEye, ScanText } from "lucide-vue-next";
import { useLibrary } from "./library";

export interface DetectionOptions {
  flags: number;
  threshold: number;
  words: string[];
}
const props = defineProps<{ options: DetectionOptions; busy: boolean }>();
const emit = defineEmits<{ save: [DetectionOptions] }>();
const t = useLibrary().t;
const visuals = ref(!!(props.options.flags & 1)),
  text = ref(!!(props.options.flags & 2)),
  videos = ref(!!(props.options.flags & 4)),
  threshold = ref(props.options.threshold),
  words = ref(props.options.words.join(", "));
const keywords = computed(() => [
  ...new Set(
    words.value
      .split(/[,，\n]/)
      .map((word) => word.trim())
      .filter(Boolean),
  ),
]);
const invalid = computed(
  () => keywords.value.length > 32 || keywords.value.some((word) => word.length > 64),
);
function save() {
  emit("save", {
    flags: Number(visuals.value) + Number(text.value) * 2 + Number(videos.value) * 4,
    threshold: threshold.value,
    words: keywords.value,
  });
}
</script>
<template>
  <form @submit.prevent="save">
    <div>
      <h3>{{ t("本机离线检测", "On-device detection") }}</h3>
      <p>
        {{
          t(
            "检测默认关闭。开启后会检查整个图库。待检查、检测失败和疑似敏感的项目暂时不会出现在图库、搜索和共享中。",
            "Off by default. Enabling detection scans the entire library. Pending, failed and flagged items are hidden from the library, search and shares.",
          )
        }}
      </p>
    </div>
    <div class="rules">
      <div>
        <label
          ><ScanEye /><span>{{ t("裸露内容提醒", "Possible nudity") }}</span
          ><input v-model="visuals" type="checkbox"
        /></label>
        <label v-if="visuals" class="threshold">
          {{ t("阈值越低越敏感", "Lower thresholds are more sensitive") }}
          <input v-model.number="threshold" type="range" min="20" max="95" step="5" />
          <output>{{ threshold }}%</output>
        </label>
      </div>
      <div>
        <label
          ><ScanText /><span
            >{{ t("文字识别", "Text recognition") }}
            <small>{{
              t(
                "检查证件、银行卡和敏感截图",
                "Check identity documents, payment cards and sensitive screenshots",
              )
            }}</small> </span
          ><input v-model="text" type="checkbox"
        /></label>
        <label v-if="text || invalid" class="words">
          {{ t("自定义关键词", "Custom keywords") }}
          <input
            v-model="words"
            :aria-invalid="invalid"
            autocomplete="off"
            :placeholder="t('用逗号分隔，最多 32 个', 'Up to 32 keywords, separated by commas')"
          />
          <small v-if="invalid" class="field-hint">{{
            t(
              "最多 32 个关键词，每个不超过 64 个字符。",
              "Use up to 32 keywords of at most 64 characters each.",
            )
          }}</small>
        </label>
      </div>
      <div>
        <label
          ><Film /><span
            >{{ t("视频抽帧检测", "Video sampling") }}
            <small>{{
              t(
                "每段视频抽取 5 帧，应用上方已开启的检测规则。",
                "Check five frames per video using the rules enabled above.",
              )
            }}</small>
            <small v-if="videos && !visuals && !text" class="field-hint">{{
              t("请先开启至少一项检测规则。", "Enable at least one rule above.")
            }}</small> </span
          ><input v-model="videos" type="checkbox"
        /></label>
      </div>
    </div>
    <p>
      {{
        t(
          "关闭检测会放行自动标记的项目，手动隔离不受影响。检测可能误判或遗漏。规则保存在本机，请勿输入真实密码或卡号。",
          "Turning detection off releases automatic flags and keeps manual isolation. Detection can make mistakes. Rules are stored locally. Never enter real passwords or card numbers.",
        )
      }}
    </p>
    <button class="primary" :disabled="busy || invalid || (videos && !visuals && !text)">
      {{ t("保存并重新检查", "Save and rescan") }}
    </button>
  </form>
</template>
<style scoped>
form {
  padding: 0;
  gap: 12px;
}
h3 {
  font-size: 16px;
  margin: 0 0 4px;
}
.rules {
  border: 1px solid var(--border);
  background: var(--surface);
  border-radius: 8px;
}
.rules > div {
  padding: 12px 16px;
}
.rules > div + div {
  border-top: 1px solid var(--border);
}
label {
  gap: 12px;
}
svg {
  flex: none;
  width: 18px;
  height: 18px;
  color: var(--text-muted);
}
span,
input[type="range"] {
  flex: 1;
  min-width: 0;
}
.threshold,
.words {
  margin: 8px 0 0 30px;
}
.threshold input {
  padding: 0;
  min-height: 22px;
  accent-color: var(--accent);
}
.words {
  display: grid;
  gap: 5px;
}
.words input {
  width: 100%;
  min-width: 0;
}
.field-hint {
  color: var(--text-muted);
}
button {
  align-self: flex-end;
}
</style>
