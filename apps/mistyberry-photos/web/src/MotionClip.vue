<script setup lang="ts">
import { ref, shallowRef, watch, computed, onBeforeUnmount } from "vue";
import { Clapperboard, Image } from "lucide-vue-next";
import { client, feedback, request, useLibrary, type Asset } from "./library";
import { mediaAccess } from "./sources";
import { embeddedClip, findCompanion, type MotionFile } from "./motion";

const props = defineProps<{ item: Asset; original?: Blob }>();
const lib = useLibrary(),
  t = lib.t;
const pair = shallowRef<MotionFile>();
const embedded = shallowRef<Blob>();
const path = ref("");
const failed = ref(false);
const playing = ref(false);
let revision = 0;
function reset() {
  revision++;
  if (path.value.startsWith("blob:")) URL.revokeObjectURL(path.value);
  path.value = "";
  failed.value = false;
  playing.value = false;
}
onBeforeUnmount(reset);

watch(
  [() => props.item, () => !!lib.next],
  async ([item, more], _, cleanup) => {
    reset();
    pair.value = undefined;
    let cancelled = false;
    cleanup(() => {
      cancelled = true;
    });
    if (!more) {
      pair.value = findCompanion(item, lib.items);
      return;
    }
    try {
      const response = await request("/motion/" + item.source + "/" + item.key);
      if (!cancelled && response) pair.value = JSON.parse(response);
    } catch {
      // An offline companion must not prevent still-image viewing.
    }
  },
  { immediate: true },
);

watch(
  () => props.original,
  async (blob) => {
    reset();
    embedded.value = undefined;
    if (blob && /\.jpe?g$/i.test(props.item.path)) {
      const clip = await embeddedClip(blob).catch(() => undefined);
      if (blob === props.original) embedded.value = clip;
    }
  },
  { immediate: true },
);

const companion = computed(() => {
  const asset = pair.value;
  if (!asset || props.item.source !== asset.source) return undefined;
  const source = lib.sources.find((s) => s.id === asset.source);
  return mediaAccess(source, asset.path, asset.size) === "original" ? asset : undefined;
});
watch(companion, reset);
async function toggle() {
  if (playing.value) return reset();
  const token = ++revision;
  playing.value = true;
  try {
    if (embedded.value) {
      path.value = URL.createObjectURL(embedded.value);
      return;
    }
    const asset = companion.value;
    if (!asset) throw Error();
    const ticket = await client.appBackend.createStreamTicket({
      path: "/_playback/" + asset.source + "/" + asset.key,
    });
    if (!ticket.directUrl) throw Error();
    if (token === revision) path.value = ticket.directUrl;
  } catch {
    if (token === revision) {
      failed.value = true;
      void feedback.tip.error(
        t("片段不可用，请检查格式或权限。", "Clip unavailable. Check codec or access."),
      );
    }
  }
}
function onVideoError() {
  failed.value = true;
  void feedback.tip.error(
    t("片段不可用，请检查格式或权限。", "Clip unavailable. Check codec or access."),
  );
}
</script>
<template>
  <template v-if="companion || embedded">
    <video
      v-if="path && !failed"
      class="clip"
      :src="path"
      autoplay
      muted
      controls
      playsinline
      @error="onVideoError"
      @keydown.stop
    />
    <div class="toggle-motion">
      <button
        class="original"
        @click="toggle"
        :title="embedded ? t('嵌入式片段', 'Embedded clip') : companion?.path"
        :aria-pressed="playing"
      >
        <component :is="playing ? Image : Clapperboard" :size="16" />
        {{ playing ? t("返回照片", "Back to photo") : t("播放动态照片", "Play motion photo") }}
      </button>
    </div>
  </template>
</template>
<style scoped>
.clip {
  position: absolute;
  inset: 0;
  background: var(--canvas);
}
.toggle-motion {
  position: absolute;
  top: 8px;
  left: 12px;
  display: flex;
  gap: 8px;
  align-items: center;
  background: var(--surface-glass);
  border-radius: 4px;
  max-width: calc(100% - 24px);
}
</style>
