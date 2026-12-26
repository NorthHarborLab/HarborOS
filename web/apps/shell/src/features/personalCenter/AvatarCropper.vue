<script setup lang="ts">
import { computed, onBeforeUnmount, reactive, ref, watch } from "vue";
import { RotateCcw, RotateCw, Undo2 } from "lucide-vue-next";
import type { SupportedLocale } from "../settings/types";
import { cropGeometry, cropViewport, type AvatarCrop } from "./definitions";

const props = defineProps<{
  file: File;
  disabled: boolean;
  locale: SupportedLocale;
}>();

const emit = defineEmits<{
  ready: [value: boolean];
  error: [message: string];
}>();

const en = computed(() => props.locale === "en-US");
const canvas = ref<HTMLCanvasElement>();
const preview = ref<HTMLCanvasElement>();
const crop = reactive<AvatarCrop>({ rotation: 0, zoom: 1, x: 0, y: 0 });
const percent = computed(() => `${Math.round(crop.zoom * 100)}%`);
let image: HTMLImageElement | undefined;
let sourceUrl = "";
let generation = 0;
let pointer: { id: number; x: number; y: number } | undefined;

function reset() {
  Object.assign(crop, { rotation: 0, zoom: 1, x: 0, y: 0 });
}

function draw(target: HTMLCanvasElement) {
  if (!image) return;
  const context = target.getContext("2d");
  if (!context) {
    throw new Error(en.value ? "Browser cannot edit images." : "当前浏览器无法编辑图片");
  }
  const geometry = cropGeometry(image.naturalWidth, image.naturalHeight, crop);
  crop.x = geometry.x;
  crop.y = geometry.y;
  context.clearRect(0, 0, target.width, target.height);
  context.save();
  context.scale(target.width / cropViewport, target.height / cropViewport);
  context.translate(cropViewport / 2 + geometry.x, cropViewport / 2 + geometry.y);
  context.rotate((crop.rotation * Math.PI) / 180);
  context.scale(geometry.scale, geometry.scale);
  context.drawImage(image, -image.naturalWidth / 2, -image.naturalHeight / 2);
  context.restore();
}

function paint() {
  try {
    if (canvas.value) draw(canvas.value);
    if (preview.value) draw(preview.value);
  } catch (error) {
    emit("ready", false);
    emit(
      "error",
      error instanceof Error
        ? error.message
        : en.value
          ? "Image preview failed."
          : "图片预览失败，请重新选择",
    );
  }
}

watch(
  () => props.file,
  (file) => {
    const current = ++generation;
    emit("ready", false);
    image = undefined;
    if (sourceUrl) URL.revokeObjectURL(sourceUrl);
    sourceUrl = URL.createObjectURL(file);
    const next = new Image();
    next.onload = () => {
      if (current !== generation) return;
      if (next.naturalWidth * next.naturalHeight > 32_000_000) {
        emit(
          "error",
          en.value
            ? "Image resolution too large (max 32MP)."
            : "图片分辨率过高，请选择不超过 3200 万像素的图片",
        );
        return;
      }
      image = next;
      reset();
      paint();
      emit("ready", true);
    };
    next.onerror = () => {
      if (current === generation) {
        emit(
          "error",
          en.value
            ? "Cannot read image. Choose a valid PNG or JPEG."
            : "无法读取图片，请重新选择有效的 PNG 或 JPEG",
        );
      }
    };
    next.src = sourceUrl;
  },
  { immediate: true },
);

watch([crop, canvas, preview], paint, { flush: "post", deep: true });

function start(event: PointerEvent) {
  if (props.disabled || !image || pointer || (event.pointerType === "mouse" && event.button !== 0))
    return;
  pointer = { id: event.pointerId, x: event.clientX, y: event.clientY };
  (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
}

function move(event: PointerEvent) {
  if (props.disabled || pointer?.id !== event.pointerId) return;
  const size = (event.currentTarget as HTMLElement).getBoundingClientRect().width;
  crop.x += ((event.clientX - pointer.x) * cropViewport) / size;
  crop.y += ((event.clientY - pointer.y) * cropViewport) / size;
  pointer = { id: event.pointerId, x: event.clientX, y: event.clientY };
  paint();
}

function stop(event: PointerEvent) {
  if (pointer?.id === event.pointerId) pointer = undefined;
}

function nudge(event: KeyboardEvent) {
  if (props.disabled || !image) return;
  const distance = event.shiftKey ? 20 : 5;
  if (event.key === "ArrowLeft") crop.x -= distance;
  else if (event.key === "ArrowRight") crop.x += distance;
  else if (event.key === "ArrowUp") crop.y -= distance;
  else if (event.key === "ArrowDown") crop.y += distance;
  else return;
  event.preventDefault();
}

function rotate(direction: number) {
  crop.rotation = (crop.rotation + direction + 360) % 360;
  crop.x = 0;
  crop.y = 0;
}

async function exportAvatar(): Promise<File> {
  if (!image) {
    throw new Error(en.value ? "Image is not ready yet." : "图片尚未准备好，请稍后重试");
  }
  const output = document.createElement("canvas");
  output.width = output.height = 512;
  draw(output);
  const blob = await new Promise<Blob>((resolve, reject) => {
    output.toBlob(
      (value) =>
        value
          ? resolve(value)
          : reject(new Error(en.value ? "Failed to crop image." : "图片裁剪失败，请重新选择")),
      "image/png",
    );
  });
  if (blob.size > 2 * 1024 * 1024) {
    throw new Error(
      en.value ? "Cropped avatar exceeds 2 MB." : "裁剪后的头像超过 2 MB，请重新选择图片",
    );
  }
  return new File([blob], "avatar.png", { type: "image/png" });
}

defineExpose({ exportAvatar });

onBeforeUnmount(() => {
  generation++;
  if (sourceUrl) URL.revokeObjectURL(sourceUrl);
  image = undefined;
  pointer = undefined;
});
</script>

<template>
  <section class="avatar-cropper" :aria-label="en ? 'Avatar cropper' : '头像裁剪'">
    <div class="crop-layout">
      <div class="crop-main">
        <canvas
          ref="canvas"
          :width="cropViewport"
          :height="cropViewport"
          class="crop-stage"
          tabindex="0"
          role="img"
          :aria-label="
            en
              ? 'Drag image to reposition avatar or use arrow keys'
              : '拖动图片调整头像位置，也可使用方向键移动'
          "
          @pointerdown.prevent="start"
          @pointermove="move"
          @pointerup="stop"
          @pointercancel="stop"
          @lostpointercapture="stop"
          @keydown="nudge"
        />
        <p class="crop-help">
          {{
            en
              ? "Drag to adjust position; contents inside the frame become your avatar."
              : "拖动图片调整位置，方框内的内容将作为头像"
          }}
        </p>
      </div>
      <div class="crop-preview">
        <canvas
          ref="preview"
          width="128"
          height="128"
          :aria-label="en ? 'Circular avatar preview' : '圆形头像预览'"
        />
        <span>{{ en ? "Preview" : "头像预览" }}</span>
        <small>{{ en ? "Saved as 512 × 512" : "保存为 512 × 512" }}</small>
      </div>
    </div>
    <div class="crop-controls">
      <label class="crop-zoom">
        <span>{{ en ? "Zoom" : "缩放" }}</span>
        <input
          v-model.number="crop.zoom"
          type="range"
          min="1"
          max="4"
          step="0.01"
          :disabled="disabled"
          :aria-label="en ? 'Avatar zoom' : '头像缩放'"
        />
        <output>{{ percent }}</output>
      </label>
      <div class="crop-actions">
        <button
          type="button"
          class="button secondary"
          :disabled="disabled"
          :aria-label="en ? 'Rotate left' : '向左旋转头像'"
          @click="rotate(-90)"
        >
          <RotateCcw :size="16" />
        </button>
        <button
          type="button"
          class="button secondary"
          :disabled="disabled"
          :aria-label="en ? 'Rotate right' : '向右旋转头像'"
          @click="rotate(90)"
        >
          <RotateCw :size="16" />
        </button>
        <button type="button" class="button secondary" :disabled="disabled" @click="reset">
          <Undo2 :size="14" />
          <span>{{ en ? "Reset" : "复位图片" }}</span>
        </button>
      </div>
    </div>
  </section>
</template>

<style scoped>
.avatar-cropper {
  display: grid;
  gap: 14px;
}
.crop-layout {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 24px;
}
.crop-main {
  min-width: 0;
}
.crop-stage {
  display: block;
  width: min(288px, 100%);
  aspect-ratio: 1;
  height: auto;
  background: var(--surface-muted);
  outline: 1px solid var(--border-strong);
  cursor: grab;
  touch-action: none;
}
.crop-stage:active {
  cursor: grabbing;
}
.crop-stage:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 3px;
}
.crop-help {
  margin: 8px 0 0;
  max-width: 288px;
  font-size: 12px;
  line-height: 1.6;
  color: var(--text-muted);
}
.crop-preview {
  display: grid;
  justify-items: center;
  gap: 8px;
  flex: none;
  color: var(--text);
  font-size: 13px;
}
.crop-preview canvas {
  width: 80px;
  height: 80px;
  border-radius: 50%;
  background: var(--surface-muted);
}
.crop-preview small {
  font-size: 12px;
  color: var(--text-muted);
}
.crop-controls {
  display: grid;
  gap: 10px;
}
.crop-zoom {
  display: flex;
  align-items: center;
  gap: 10px;
  font-size: 13px;
  color: var(--text);
}
.crop-zoom input {
  flex: 1;
  accent-color: var(--accent);
}
.crop-zoom output {
  width: 44px;
  text-align: right;
  font-variant-numeric: tabular-nums;
  color: var(--text-muted);
}
.crop-actions {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 8px;
}
</style>
