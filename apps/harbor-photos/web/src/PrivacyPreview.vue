<script setup lang="ts">
import { onBeforeUnmount, ref } from "vue";
import { Eye, EyeOff } from "lucide-vue-next";
import { client, feedback, useLibrary } from "./library";
import type { Original } from "./vault";

const props = defineProps<{
  item: Original & { video?: boolean; path: string };
  label: string;
  disabled: boolean;
}>();
const t = useLibrary().t;
const preview = ref(""),
  active = ref(false),
  failed = ref(false),
  ready = ref(false);
let pending: AbortController | undefined;

function hide() {
  pending?.abort();
  if (preview.value.startsWith("blob:")) URL.revokeObjectURL(preview.value);
  preview.value = "";
  active.value = ready.value = false;
}
function fail() {
  hide();
  failed.value = true;
  void feedback.tip.error(t("预览不可用", "Preview unavailable"));
}
async function reveal() {
  const { item } = props;
  active.value = true;
  failed.value = false;
  pending = new AbortController();
  const { signal } = pending;
  try {
    const ticket = await client.appBackend.createStreamTicket({
      path: item.video
        ? "/_playback/" + item.source + "/" + item.key
        : "/render/" + item.source + "/" + item.key + "/hd",
    });
    if (signal.aborted) return;
    if (!ticket.directUrl) throw Error("ticket");
    if (item.video) {
      preview.value = ticket.directUrl;
      return;
    }
    const res = await fetch(ticket.directUrl, { signal, credentials: "omit", cache: "no-store" });
    if (!res.ok) throw Error("preview");
    const blob = await res.blob();
    if (!signal.aborted) preview.value = URL.createObjectURL(blob);
  } catch {
    if (!signal.aborted) fail();
  }
}
onBeforeUnmount(hide);
defineExpose({ active, hide });
</script>
<template>
  <section class="inspector" :aria-label="t('项目预览', 'Item preview')">
    <div class="canvas">
      <template v-if="preview">
        <video
          v-if="item.video"
          :src="preview"
          controls
          playsinline
          @loadeddata="ready = true"
          @error="fail"
        />
        <img v-else :src="preview" :alt="label" @load="ready = true" @error="fail" />
      </template>
      <div v-else class="privacy-mask">
        <EyeOff aria-hidden="true" />
        <strong>{{
          failed
            ? t("预览不可用", "Preview unavailable")
            : active
              ? t("正在加载…", "Loading…")
              : t("预览已隐藏", "Preview hidden")
        }}</strong>
        <small>{{ t("切换项目后会自动隐藏预览。", "Switching items hides the preview.") }}</small>
      </div>
    </div>
    <div class="caption">
      <span aria-live="polite">{{ ready && preview ? item.path : label }}</span>
      <button :disabled="disabled" @click="active ? hide() : reveal()">
        <EyeOff v-if="active" /><Eye v-else />{{
          active ? t("隐藏", "Hide") : t("查看预览", "Reveal")
        }}
      </button>
    </div>
  </section>
</template>
<style scoped>
.inspector {
  min-width: 0;
  display: grid;
  grid-template-rows: minmax(0, 1fr) auto;
  background: var(--surface-muted);
}
.canvas {
  position: relative;
  min-height: 0;
  overflow: hidden;
  container-type: size;
  display: grid;
  place-items: center;
}
.canvas video,
.canvas img {
  position: absolute;
  width: 100%;
  height: 100%;
  object-fit: contain;
}
.privacy-mask {
  text-align: center;
  padding: 8px 16px;
}
.privacy-mask svg {
  width: 36px;
  height: 36px;
  stroke-width: 1.5;
  color: var(--text-muted);
}
.privacy-mask strong {
  display: block;
  margin-block: 8px 2px;
  font-size: 16px;
}
.caption {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 10px 14px;
  background: var(--surface);
  border-top: 1px solid var(--border);
}
.caption span {
  min-width: 0;
  font-weight: 600;
  overflow-wrap: anywhere;
  max-height: 3em;
  overflow: auto;
}
.caption button {
  color: var(--accent-text);
  border-color: var(--accent-border);
}
@media (max-height: 520px), (max-width: 620px) {
  .caption {
    padding: 6px 8px;
  }
  .privacy-mask strong {
    margin: 0;
    font-size: 14px;
  }
  .privacy-mask svg {
    height: 24px;
    width: 24px;
  }
  .privacy-mask small {
    display: none;
  }
}
@container (max-height: 112px) {
  .privacy-mask small {
    display: none;
  }
  .privacy-mask strong {
    margin-top: 0;
    font-size: 14px;
  }
}
@container (max-height: 72px) {
  .privacy-mask svg {
    display: none;
  }
}
</style>
