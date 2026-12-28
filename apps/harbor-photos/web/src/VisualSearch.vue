<script setup lang="ts">
import { computed, ref, shallowRef, onBeforeUnmount, watch } from "vue";
import { ScanSearch, ImagePlus, Check } from "lucide-vue-next";
import { useLibrary, identity, reference, video, request, type Asset } from "./library";
import { sampleImage } from "./examples";
import MediaView from "./MediaView.vue";
const emit = defineEmits<{ open: [item: Asset]; changed: [] }>();
const lib = useLibrary(),
  t = lib.t;
const eligible = computed(() =>
  lib.items.filter((item) => !video(item) && lib.access(item) === "original"),
);
const ready = computed(() => eligible.value.filter((item) => item.example));
const pending = computed(() => eligible.value.filter((item) => !item.example));
const available = computed(() => new Map(ready.value.map((item) => [identity(item), item])));
const labels = computed(() => [...new Set(ready.value.flatMap((item) => item.tags || []))].sort());
const file = ref<HTMLInputElement>();
const search = ref(""),
  tag = ref(""),
  problem = ref(""),
  message = ref("");
const progress = ref(0),
  busy = ref(false),
  confirmClear = ref(false);
const ranking = shallowRef<{ id: string; score: number }[]>([]);
const results = computed(() =>
  ranking.value.flatMap((row) => {
    const item = available.value.get(row.id);
    return item ? [{ item, score: row.score }] : [];
  }),
);
let control: AbortController | undefined;
function stop() {
  control?.abort();
}
onBeforeUnmount(stop);
watch(
  () => lib.sources.map((s) => s.id).join(),
  () => {
    stop();
    ranking.value = [];
    tag.value = "";
  },
);
function begin() {
  busy.value = true;
  problem.value = "";
  message.value = "";
  tag.value = "";
  ranking.value = [];
  progress.value = 0;
  confirmClear.value = false;
  control = new AbortController();
  return control.signal;
}
async function index() {
  if (busy.value) return;
  const todo = pending.value;
  const signal = begin();
  let failed = 0;
  try {
    const { generation } = JSON.parse(await request("/examples", "POST", { action: "start" }));
    for (let offset = 0; offset < todo.length; offset += 24) {
      const items = [];
      for (const item of todo.slice(offset, offset + 24)) {
        signal.throwIfAborted();
        try {
          const image = await lib.preview(item, false, signal);
          items.push({ ...reference(item), vector: await sampleImage(image) });
        } catch {
          signal.throwIfAborted();
          failed++;
        }
        progress.value++;
      }
      signal.throwIfAborted();
      if (items.length) await request("/examples", "POST", { action: "put", generation, items });
    }
    message.value = t("计算完成，无法解码", "Finished. Could not decode") + " " + failed;
  } catch {
    if (signal.aborted)
      message.value = t("已停止并保留已保存的批次。", "Stopped. Saved batches are retained.");
    else
      problem.value = t(
        "无法完成索引，请检查权限后继续。",
        "Indexing stopped. Check access before resuming.",
      );
  } finally {
    busy.value = false;
    emit("changed");
  }
}
async function find(sample?: Asset, local?: File) {
  if (busy.value) return;
  const signal = begin();
  try {
    const term = search.value.trim().toLocaleLowerCase();
    const label =
      labels.value.find((x) => x.toLocaleLowerCase() === term) ??
      labels.value
        .filter((x) => term.includes(x.toLocaleLowerCase()))
        .sort((a, b) => b.length - a.length)[0];
    const samples = sample
      ? [sample]
      : local
        ? []
        : ready.value.filter((item) => !!label && item.tags?.includes(label)).slice(0, 24);
    if (!samples.length && !local) {
      message.value = t(
        "请先为示例照片添加此标签并生成索引。",
        "Tag a sample photo and index it first.",
      );
      return;
    }
    if (local && local.size > 32 * 1024 * 1024) throw Error();
    const vector = local ? await sampleImage(local) : undefined;
    const candidates = ready.value.filter(
      (item) =>
        !samples.includes(item) && !(!sample && !local && label && item.tags?.includes(label)),
    );
    const hits: { id: string; score: number }[] = [];
    for (let start = 0; start < candidates.length; start += 160) {
      signal.throwIfAborted();
      const items = candidates.slice(start, start + 160).map(reference);
      const rows = JSON.parse(
        await request("/examples", "POST", {
          action: "query",
          samples: samples.map(reference),
          items,
          vector,
        }),
      );
      hits.push(...rows);
      progress.value += items.length;
    }
    signal.throwIfAborted();
    ranking.value = hits.sort((a, b) => b.score - a.score).slice(0, 48);
    tag.value = sample || local ? "" : (label ?? "");
    message.value = hits.length
      ? t(
          "按视觉相似度排序，分数不代表识别概率。",
          "Sorted by visual similarity, not a probability.",
        )
      : t("未找到其他已索引照片。", "No other indexed photos.");
  } catch {
    if (!signal.aborted)
      problem.value = t(
        "无法检索。请检查目录授权或使用 32 MiB 以内的常用图片。",
        "Search failed. Check permissions or use a supported image up to 32 MiB.",
      );
  } finally {
    busy.value = false;
  }
}
function chosen(e: Event) {
  const field = e.target as HTMLInputElement;
  const input = field.files?.[0];
  field.value = "";
  if (input) void find(undefined, input);
}
async function accept(item: Asset) {
  if (busy.value || !tag.value) return;
  busy.value = true;
  try {
    await request("/organize", "POST", {
      action: "tag",
      name: tag.value,
      items: [reference(item)],
    });
    ranking.value = ranking.value.filter((r) => r.id !== identity(item));
    emit("changed");
  } catch {
    problem.value = t("无法添加标签。", "Could not add tag.");
  } finally {
    busy.value = false;
  }
}
async function clear() {
  begin();
  try {
    await request("/examples", "POST", { action: "clear" });
    emit("changed");
    message.value = t(
      "已清除示例特征，标签和原件保留。",
      "Example features cleared. Tags and originals remain.",
    );
  } catch {
    problem.value = t("清除失败。", "Could not clear features.");
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <details v-if="eligible.length" class="examples">
    <summary>
      <ScanSearch :size="17" /> {{ t("按示例找图", "Search by example") }} · {{ ready.length }} /
      {{ eligible.length }}
    </summary>
    <p>
      {{
        t(
          "在本机从已授权照片的缩略图提取色彩和轮廓，保存到相册私库。用自己标过的物体标签查找相似照片，建议须手动采纳。",
          "Locally index colors and edges from authorized thumbnails. Your own tagged examples suggest similar photos. You choose which tags to apply.",
        )
      }}
    </p>
    <div class="example-tools">
      <button v-if="busy" @click="stop">{{ t("停止", "Stop") }} · {{ progress }}</button>
      <template v-else-if="confirmClear">
        <button @click="confirmClear = false">{{ t("取消", "Cancel") }}</button>
        <button @click="clear">
          {{ t("确认清除所有示例特征", "Clear all example features") }}
        </button>
      </template>
      <template v-else>
        <button :disabled="!!lib.next || !pending.length" @click="index">
          {{ t("计算未索引照片", "Index missing photos") }} · {{ pending.length }}
        </button>
        <button v-if="ready.length" @click="confirmClear = true">
          {{ t("清除索引", "Clear index") }}
        </button>
      </template>
    </div>
    <form v-if="ready.length" class="example-tools" @submit.prevent="find()">
      <input
        v-model="search"
        list="sample-labels"
        type="search"
        :aria-label="t('示例标签', 'Example tag')"
        :placeholder="t('输入已有的物体标签', 'Enter an existing object tag')"
      />
      <datalist id="sample-labels">
        <option v-for="label in labels" :key="label" :value="label" />
      </datalist>
      <button type="submit" class="primary" :disabled="busy || !search.trim()">
        {{ t("寻找相似照片", "Find similar") }}
      </button>
      <button type="button" :disabled="busy" @click="file?.click()">
        <ImagePlus />{{ t("以图搜图", "Use image") }}
      </button>
      <input
        ref="file"
        type="file"
        hidden
        accept="image/jpeg,image/png,image/webp,image/avif"
        @change="chosen"
      />
    </form>
    <p v-if="problem" role="alert" class="danger">{{ problem }}</p>
    <p v-else-if="message" role="status">{{ message }}</p>
    <div v-if="ready.length" class="examples-list" :class="{ scroll: !results.length }">
      <article
        v-for="{ item, score } in results.length
          ? results
          : ready.slice(0, 48).map((item) => ({ item, score: 0 }))"
        :key="identity(item)"
      >
        <button class="cover" :title="item.path" @click="emit('open', item)">
          <MediaView :item="item" />
        </button>
        <small v-if="results.length"
          >{{ t("相似度", "Similarity") }} {{ Math.round(score * 100) }}%</small
        >
        <button v-if="tag && results.length" :disabled="busy" @click="accept(item)">
          <Check />{{ tag }}
        </button>
        <button v-else :disabled="busy" @click="find(item)">{{ t("找相似", "Similar") }}</button>
      </article>
    </div>
  </details>
</template>
<style scoped>
.examples {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 0 12px;
  margin-top: 12px;
}
summary {
  cursor: pointer;
  line-height: 40px;
  font-weight: 600;
}
summary svg {
  vertical-align: middle;
  margin-inline: 4px;
}
.example-tools {
  display: flex;
  align-items: center;
  flex-flow: row wrap;
  gap: 6px;
  padding: 8px 0;
}
.example-tools input {
  flex: 1;
  min-width: 135px;
}
.examples-list {
  padding-block: 10px;
  display: grid;
  gap: 12px;
  grid-template-columns: repeat(auto-fill, minmax(120px, 1fr));
}
.examples-list.scroll {
  display: flex;
  overflow-x: auto;
}
.examples-list.scroll article {
  width: 125px;
  flex-shrink: 0;
}
.examples-list article button {
  max-width: 100%;
  white-space: normal;
  overflow-wrap: anywhere;
}
</style>
