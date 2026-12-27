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
import { ImageOff, Play, LoaderCircle, Film, LockKeyhole } from "lucide-vue-next";
import { client, label, video, identity, useLibrary, type Media } from "./library";
const props = defineProps<{
  item: Media;
  full?: boolean;
  original?: boolean;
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
const access = computed(() => library.access(props.item));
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
  [visible, access, () => props.original, () => identity(props.item)],
  ([show, mode], _, cleanup) => {
    const controller = new AbortController();
    cleanup(() => {
      controller.abort();
      if (url.value.startsWith("blob:")) URL.revokeObjectURL(url.value);
      url.value = "";
    });
    if (!show || mode === "restricted") return;
    const item = props.item;
    failed.value = false;
    if (mode === "missing" || mode === "oversize") {
      failed.value = true;
      return;
    }
    const load = async () => {
      if (controller.signal.aborted) return;
      try {
        const signal = controller.signal;
        if (props.full && video(item)) {
          const key = "source" in item ? item.source + "/" + item.key : "shared/" + item.id;
          const ticket = await client.appBackend.createStreamTicket({ path: "/_playback/" + key });
          if (!ticket.directUrl) throw new Error("ticket");
          if (!signal.aborted) url.value = ticket.directUrl;
          return;
        }
        const swap = (data: Blob) => {
          if (signal.aborted) return;
          if (url.value) URL.revokeObjectURL(url.value);
          url.value = URL.createObjectURL(data);
        };
        if ((mode === "preview" && props.full) || props.original)
          swap(await library.blob(item, signal));
        else {
          swap(await library.preview(item, false, signal));
          if (props.full && !signal.aborted) swap(await library.preview(item, true, signal));
        }
      } catch {
        if (!controller.signal.aborted && !url.value) failed.value = true;
      }
    };
    void (props.full ? load() : limited(load));
  },
  { immediate: true },
);
</script>
<template>
  <span ref="host" class="media" :title="label(item)">
    <template v-if="access === 'restricted'">
      <LockKeyhole :size="full ? 32 : 21" />
      <slot v-if="full" name="access" />
      <template v-else>
        <small>{{ library.t("需要原件权限", "Original access required") }}</small>
        <small>{{ label(item).split("/").pop() }}</small>
      </template>
    </template>
    <template v-else-if="failed">
      <component :is="video(item) ? Film : ImageOff" :size="25" />
      <small>{{
        !full
          ? label(item).split("/").pop()
          : access === "oversize"
            ? library.t(
                "文件超过 128 MiB，暂不支持预览。",
                "Files over 128 MiB cannot be previewed.",
              )
            : library.t(
                "无法读取或解码此文件，请刷新后重试。",
                "Could not read or decode this file. Refresh and try again.",
              )
      }}</small>
    </template>
    <template v-else-if="url">
      <video
        v-if="video(item) && full"
        :src="url"
        :controls="full"
        :muted="!full"
        playsinline
        preload="metadata"
        @error="failed = true"
      />
      <img v-else :src="url" :style="cropStyle" :alt="label(item)" @error="failed = true" />
    </template>
    <LoaderCircle v-else-if="visible" class="spin" :size="18" />
    <Play
      v-if="video(item) && !full && access !== 'restricted'"
      class="play"
      :size="17"
      fill="currentColor"
    />
  </span>
</template>
