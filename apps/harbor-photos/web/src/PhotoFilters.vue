<script setup lang="ts">
import { computed, ref } from "vue";
import { ListFilter } from "lucide-vue-next";
import { request, useLibrary, type Asset } from "./library";
import {
  emptyFilter,
  hasLimits,
  screenMedia,
  validLimits,
  type DisplayFilter,
} from "./display-filter";
const props = defineProps<{ candidates: Asset[] }>();
const query = defineModel<string>({ required: true });
const lib = useLibrary();
const t = lib.t;
const form = ref<HTMLDialogElement>();
const draft = ref("");
const title = computed(() => t("筛选与搜索", "Filter and search"));
const options = ref<Record<string, string>>({});
const busy = ref(false);
const failed = ref(false);
const editing = ref(false);
const range = ref<Record<keyof DisplayFilter, number | "">>(emptyFilter());
const normalized = computed<DisplayFilter>(() => ({
  minPixels: Number(range.value.minPixels),
  maxPixels: Number(range.value.maxPixels),
  minKiB: Number(range.value.minKiB),
  maxKiB: Number(range.value.maxKiB),
}));
const preview = computed(() =>
  editing.value ? screenMedia(props.candidates, normalized.value) : null,
);
function open() {
  draft.value = query.value;
  options.value = {};
  range.value = {
    minPixels: lib.displayFilter.minPixels || "",
    maxPixels: lib.displayFilter.maxPixels || "",
    minKiB: lib.displayFilter.minKiB || "",
    maxKiB: lib.displayFilter.maxKiB || "",
  };
  failed.value = false;
  editing.value = true;
  form.value?.showModal();
}
async function apply(clear = false) {
  const next = clear ? emptyFilter() : normalized.value;
  if (busy.value || !validLimits(next)) return;
  const search = clear
    ? ""
    : [
        draft.value.trim(),
        ...Object.entries(options.value)
          .filter(([, v]) => String(v).trim())
          .map(([k, v]) => k + ':"' + String(v).replaceAll('"', "").trim() + '"'),
      ]
        .filter(Boolean)
        .join(" ");
  failed.value = false;
  busy.value = true;
  try {
    if (JSON.stringify(next) !== JSON.stringify(lib.displayFilter)) {
      lib.displayFilter = JSON.parse(await request("/display-filter", "POST", next));
    }
    query.value = search;
    form.value?.close();
  } catch {
    failed.value = true;
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <button
    :aria-label="title"
    :title="title"
    :aria-pressed="hasLimits(lib.displayFilter)"
    @click="open"
  >
    <ListFilter />
  </button>
  <dialog
    ref="form"
    :aria-label="title"
    @cancel="busy && $event.preventDefault()"
    @close="editing = false"
  >
    <form @submit.prevent="apply()">
      <h2>{{ title }}</h2>
      <fieldset :disabled="busy">
        <legend>{{ t("个人显示规则", "Personal display filters") }}</legend>
        <div
          v-for="row in [
            { title: t('总像素', 'Total pixels'), low: 'minPixels', high: 'maxPixels' },
            { title: t('大小 (KiB)', 'Size (KiB)'), low: 'minKiB', high: 'maxKiB' },
          ] as const"
          :key="row.low"
          class="range"
        >
          <span>{{ row.title }}</span>
          <input
            v-model.number="range[row.low]"
            type="number"
            min="0"
            max="2147483647"
            step="1"
            :aria-label="row.title + ' ' + t('下限', 'Minimum')"
            :placeholder="t('下限', 'Min')"
          />
          <input
            v-model.number="range[row.high]"
            type="number"
            min="0"
            max="2147483647"
            step="1"
            :aria-label="row.title + ' ' + t('上限', 'Maximum')"
            :placeholder="t('上限', 'Max')"
          />
        </div>
        <small>{{
          t(
            "按账号保存。总像素为宽乘高，视频按单帧计算。留空或填 0 表示不限。未知尺寸只按文件大小判断。",
            "Saved for your account. Pixels are width × height per image or video frame. Blank or 0 means unlimited. Unknown dimensions use file size only.",
          )
        }}</small>
        <small v-if="!validLimits(normalized)" class="danger" role="alert">{{
          t(
            "请填非负整数，上限不能低于下限。",
            "Use whole numbers from 0, with maximum at least minimum.",
          )
        }}</small>
        <small v-else-if="preview">
          {{ t("当前已加载结果中，预计过滤", "Would hide from loaded results") }}
          {{ preview.hidden }} · {{ t("尺寸未知", "Unknown dimensions") }} {{ preview.unknown }}
        </small>
        <small>{{
          t(
            "尺寸随预览或索引获取。筛选只影响浏览，不会删除文件、停止索引或限制共享。",
            "Dimensions come from previews or indexing. Filters only affect browsing. Files, indexing and shares are unchanged.",
          )
        }}</small>
      </fieldset>
      <input
        type="search"
        v-model="draft"
        :aria-label="t('关键词', 'Keywords')"
        :placeholder="t('关键词、标签或图片中的文字', 'Keywords, tags or text in photos')"
      />
      <small>{{
        t(
          "空格同时匹配多个词，减号排除。示例 小林 小王 -夜景 ★",
          "Spaces combine terms, minus excludes. Example Lin Wang -night ★",
        )
      }}</small>
      <label
        v-for="(label, key) in {
          camera: t('相机', 'Camera'),
          lens: t('镜头', 'Lens'),
          person: t('人物', 'Person'),
          tag: t('标签', 'Tag'),
          rating: t('最低评分', 'Minimum rating'),
          from: t('起始日期', 'From'),
          to: t('结束日期', 'Through'),
        }"
        :key="key"
        >{{ label
        }}<input
          v-model="options[key]"
          :type="key === 'from' || key === 'to' ? 'date' : key === 'rating' ? 'number' : 'text'"
          :min="key === 'rating' ? 0 : undefined"
          :max="key === 'rating' ? 5 : undefined"
      /></label>
      <p v-if="failed" class="danger" role="alert">
        {{ t("无法保存显示规则，请重试。", "Could not save display filters. Try again.") }}
      </p>
      <footer>
        <button type="button" :disabled="busy" @click="apply(true)">
          {{ t("清除筛选", "Clear filters") }}</button
        ><button type="button" :disabled="busy" @click="form?.close()">
          {{ t("取消", "Cancel") }}</button
        ><button class="primary" :disabled="busy || !validLimits(normalized)">
          {{ t("应用", "Apply") }}
        </button>
      </footer>
    </form>
  </dialog>
</template>
<style scoped>
fieldset {
  display: grid;
  gap: 8px;
  min-width: 0;
  padding: 10px;
  border: 1px solid var(--border);
  border-radius: 6px;
}
.range {
  display: grid;
  grid-template-columns: minmax(78px, 1fr) repeat(2, minmax(0, 1fr));
  gap: 6px;
  align-items: center;
}
.range input {
  min-width: 0;
}
form label input {
  width: 65%;
  margin-inline-start: auto;
}
</style>
