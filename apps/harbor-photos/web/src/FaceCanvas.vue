<script setup lang="ts">
import { ref, watch } from "vue";
import { useLibrary, type Asset, identity } from "./library";
import { frame, rectangle, type FaceBox, type FaceMark } from "./faces-data";

const props = defineProps<{ photo: Asset; active?: string; editing: boolean }>();
const emit = defineEmits<{ select: [face: FaceMark] }>();
const crop = defineModel<FaceBox>({ required: true });
const lib = useLibrary(),
  t = lib.t;
const image = ref(""),
  problem = ref(false),
  loaded = ref(false);
const start = ref<[number, number]>();
const point = (e: PointerEvent): [number, number] => {
  const bounds = (e.currentTarget as HTMLElement).getBoundingClientRect();
  return [(e.clientX - bounds.left) / bounds.width, (e.clientY - bounds.top) / bounds.height];
};
function draw(e: PointerEvent) {
  if (!props.editing || !loaded.value || e.button !== 0) return;
  (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
  start.value = point(e);
}
function stretch(e: PointerEvent) {
  if (!start.value || !props.editing) return;
  crop.value = rectangle(...start.value, ...point(e));
}
function key(e: KeyboardEvent) {
  const [x, y, w, h] = crop.value;
  const dx = e.key === "ArrowLeft" ? -0.01 : e.key === "ArrowRight" ? 0.01 : 0;
  const dy = e.key === "ArrowUp" ? -0.01 : e.key === "ArrowDown" ? 0.01 : 0;
  if (!dx && !dy) return;
  e.preventDefault();
  crop.value = e.shiftKey
    ? [x, y, Math.min(1 - x, Math.max(0.01, w + dx)), Math.min(1 - y, Math.max(0.01, h + dy))]
    : [Math.max(0, Math.min(1 - w, x + dx)), Math.max(0, Math.min(1 - h, y + dy)), w, h];
}
watch(
  () => identity(props.photo),
  async (_, __, cleanup) => {
    const ac = new AbortController();
    problem.value = false;
    loaded.value = false;
    image.value = "";
    cleanup(() => {
      ac.abort();
      if (image.value) URL.revokeObjectURL(image.value);
    });
    try {
      if (!["original", "preview"].includes(lib.access(props.photo))) throw Error();
      const preview = await lib.preview(props.photo, true, ac.signal);
      if (!ac.signal.aborted) image.value = URL.createObjectURL(preview);
    } catch {
      if (!ac.signal.aborted) problem.value = true;
    }
  },
  { immediate: true },
);
</script>
<template>
  <div class="face-stage">
    <small v-if="problem">{{
      t("无法读取预览，请复核目录权限。", "Preview unavailable. Check folder permissions.")
    }}</small>
    <div
      v-else-if="image"
      class="plane"
      :class="{ editing }"
      @pointerdown="draw"
      @pointermove="stretch"
      @lostpointercapture="start = undefined"
      @pointercancel="start = undefined"
      @pointerup="start = undefined"
    >
      <img
        :src="image"
        :alt="photo.path"
        draggable="false"
        @load="loaded = true"
        @error="problem = true"
      />
      <template v-if="loaded">
        <button
          v-if="editing"
          class="face-frame active"
          :style="frame(crop)"
          :aria-label="t('移动人脸框', 'Move face box')"
          @keydown="key"
        />
        <template v-else>
          <button
            v-for="person in photo.people.filter(
              (p) => (!p.hidden && !p.ignored) || p.face === active,
            )"
            :key="person.face"
            class="face-frame"
            :class="{ active: person.face === active }"
            :style="frame(person.crop)"
            :aria-label="person.name || t('未命名人物', 'Unnamed person')"
            @click="emit('select', person)"
          >
            <span>{{ person.name || t("未命名", "Unnamed") }}</span>
          </button>
        </template>
      </template>
    </div>
  </div>
</template>
<style scoped>
.face-stage {
  display: grid;
  place-items: center;
  min-height: 90px;
  background: var(--surface-subtle);
  border-radius: 8px;
  overflow: hidden;
}
.plane {
  position: relative;
  max-width: 100%;
  user-select: none;
}
.plane img {
  display: block;
  max-width: 100%;
  width: auto;
  height: auto;
  max-height: min(48vh, 440px);
}
.plane.editing {
  touch-action: none;
  cursor: crosshair;
}
button.face-frame {
  position: absolute;
  padding: 0;
  min-height: 0;
  background: transparent;
  border: 2px solid var(--surface-elevated);
  box-shadow: var(--shadow-soft);
  display: block;
  overflow: hidden;
}
button.face-frame.active {
  border-color: var(--accent);
  outline: 1px solid var(--accent);
  outline-offset: 1px;
}
button.face-frame:hover {
  background: var(--accent-subtle);
}
button.face-frame span {
  position: absolute;
  inset: auto 0 0;
  display: block;
  text-overflow: ellipsis;
  overflow: hidden;
  font-size: 12px;
  color: var(--text-strong);
  background: var(--surface-glass);
}
</style>
