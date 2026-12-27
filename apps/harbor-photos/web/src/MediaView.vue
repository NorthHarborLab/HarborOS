<script lang="ts">
let active = 0;
const queue: Array<() => void> = [];
async function limited(load: () => Promise<void>) {
  if (active >= 2) await new Promise<void>((resolve) => queue.push(resolve));
  active++;
  try {
    await load();
  } finally {
    active--;
    queue.shift()?.();
  }
}
</script>
<script lang="ts" setup>
import { computed, onMounted, onBeforeUnmount, ref, watch } from "vue";
import { ImageOff, Play, LoaderCircle, Film } from "lucide-vue-next";
import { label, video, useLibrary, type Media } from "./library";
const props = defineProps<{
  item: Media;
  full?: boolean;
  crop?: [number, number, number, number];
}>();
const cropStyle = computed(() => {
  if (!props.crop) return;
  const [x, y, w, h] = props.crop;
  return {
    position: "absolute" as const,
    left: (-x * 100) / w + "%",
    top: (-y * 100) / h + "%",
    width: 100 / w + "%",
    height: 100 / h + "%",
    maxWidth: "none",
  };
});
const library = useLibrary();
const host = ref<HTMLElement>();
const url = ref("");
const failed = ref(false);
const visible = ref(!!props.full);
const observer = new IntersectionObserver(
  (entries) => {
    visible.value = entries.some((e) => e.isIntersecting);
  },
  { rootMargin: "180px" },
);
onMounted(() => {
  if (!props.full) observer.observe(host.value!);
});
onBeforeUnmount(() => observer.disconnect());
watch(
  visible,
  (show, _, cleanup) => {
    const controller = new AbortController();
    cleanup(() => {
      controller.abort();
      if (url.value) URL.revokeObjectURL(url.value);
      url.value = "";
    });
    if (!show) return;
    const item = props.item;
    failed.value = false;
    const size = "size" in item ? item.size : item.info?.size;
    if (!props.full && (!size || size > 16 * 1048576)) {
      failed.value = true;
      return;
    }
    const load = async () => {
      if (controller.signal.aborted) return;
      try {
        const data = await library.blob(item, controller.signal);
        if (!controller.signal.aborted) url.value = URL.createObjectURL(data);
      } catch {
        if (!controller.signal.aborted) failed.value = true;
      }
    };
    void (props.full ? load() : limited(load));
  },
  { immediate: true },
);
</script>
<template>
  <span ref="host" class="media" :title="label(item)">
    <template v-if="failed">
      <component :is="video(item) ? Film : ImageOff" :size="25" />
      <small>{{
        full
          ? library.t(
              "无法打开，请检查原件权限、格式或大小。",
              "Check original access, format and size.",
            )
          : label(item).split("/").pop()
      }}</small>
    </template>
    <template v-else-if="url">
      <video
        v-if="video(item)"
        :src="url"
        :controls="full"
        :muted="!full"
        playsinline
        preload="auto"
        @error="failed = true"
      />
      <img v-else :src="url" :style="cropStyle" :alt="label(item)" @error="failed = true" />
    </template>
    <LoaderCircle v-else-if="visible" class="spin" :size="18" />
    <Play v-if="video(item) && !full" class="play" :size="17" fill="currentColor" />
  </span>
</template>
