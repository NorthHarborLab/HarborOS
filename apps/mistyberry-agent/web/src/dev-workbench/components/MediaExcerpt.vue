<script setup lang="ts">
import { computed, onMounted, onBeforeUnmount, ref, shallowRef, watch } from "vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { tAgent } from "../agentLocale";
import { agentFeedback } from "../agentFeedback";
import {
  captionExcerpt,
  captureFrame,
  elapsed,
  insertExcerpt,
  matchesMediaHeader,
  mediaAccept,
  mediaLimit,
  mediaType,
  watchSegmentEnd,
} from "../helpers/media";
import { useLocalVoice } from "../useLocalVoice";

const props = defineProps<{ initial?: File; draft: string; canStage: boolean }>();
const emit = defineEmits<{ cancel: []; stage: [file: File]; append: [text: string] }>();
const issue = ref("");
watch(issue, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
const note = ref("");
const selected = shallowRef<File>();
const url = ref("");
const player = ref<HTMLMediaElement>();
const fileInput = ref<HTMLInputElement>();
const captions = ref<HTMLInputElement>();
const video = computed(() => mediaType(selected.value?.name ?? "")?.startsWith("video/"));
const ready = ref(false);
const position = ref(0);
const duration = ref(0);
const start = ref(0);
const end = ref(0);
const working = ref(false);
let generation = 0;
let cancelSegment: (() => void) | undefined;
const { mode, seconds, lang, downloadable, clear, record, dictate, finish } = useLocalVoice(
  load,
  (text) => {
    if (note.value.length + text.length + 1 > 16000) {
      issue.value = "笔记已满，请先整理已有内容";
      return;
    }
    note.value += (note.value ? "\n" : "") + text;
  },
  (text) => {
    issue.value = text;
  },
);
const capturing = computed(() => mode.value !== "idle");
const busy = computed(() => capturing.value || working.value);
const valid = computed(() => ready.value && start.value < end.value && end.value <= duration.value);
const status = computed(
  () =>
    ({
      idle: "",
      requesting: "等待麦克风授权",
      recording: "录音中",
      checking: "检查本机语言包",
      listening: "本机听写中",
      stopping: "正在结束",
      installing: "正在安装浏览器语言包",
    })[mode.value],
);

function release() {
  generation++;
  cancelSegment?.();
  cancelSegment = undefined;
  working.value = false;
  const el = player.value;
  if (el) {
    el.pause();
    el.removeAttribute("src");
    el.load();
  }
  if (url.value) URL.revokeObjectURL(url.value);
  url.value = "";
  selected.value = undefined;
  ready.value = false;
  start.value = end.value = duration.value = position.value = 0;
}
function reset() {
  clear();
  release();
  lang.value = "zh-CN";
  downloadable.value = "";
  note.value = issue.value = "";
  if (props.initial) load(props.initial);
}
async function load(file: File) {
  const type = mediaType(file.name);
  if (!type || !file.size || file.size > mediaLimit) {
    issue.value = "请选择 32 MiB 以内的非空音视频文件";
    return;
  }
  release();
  issue.value = "";
  const id = generation;
  working.value = true;
  try {
    const first = await file.slice(0, 12).arrayBuffer();
    if (id !== generation) return;
    if (!matchesMediaHeader(type, new Uint8Array(first))) {
      issue.value = "文件头与所选音视频格式不符";
      return;
    }
    url.value = URL.createObjectURL(new Blob([file], { type }));
    selected.value = file;
  } catch {
    if (id === generation) issue.value = "无法读取媒体，请重新选择文件";
  } finally {
    if (id === generation) working.value = false;
  }
}
function pick() {
  const input = fileInput.value;
  const file = input?.files?.[0];
  if (input) input.value = "";
  if (file && !busy.value) load(file);
}
function mediaError(event: Event) {
  if (!url.value || event.target !== player.value) return;
  cancelSegment?.();
  ready.value = false;
  issue.value = "浏览器无法解码此文件，请检查格式或编码";
}
function metadata(event: Event) {
  const el = player.value;
  if (!el || event.target !== el || !url.value || el.error || el.readyState < 1) return;
  if (Number.isFinite(el.duration) && el.duration > 0) {
    if (end.value === duration.value) end.value = el.duration;
    duration.value = el.duration;
  }
  ready.value = true;
}
function checkPlaying() {
  if (capturing.value) pause();
}
function tick(event: Event) {
  const el = player.value;
  if (!el || el !== event.target) return;
  position.value = el.currentTime;
}
function mark(which: "start" | "end") {
  if (!player.value) return;
  cancelSegment?.();
  if (which === "start") start.value = player.value.currentTime;
  else end.value = player.value.currentTime;
}
async function playSegment() {
  if (!player.value || !valid.value) return;
  const el = player.value;
  cancelSegment?.();
  el.currentTime = start.value;
  const cancel = watchSegmentEnd(el, end.value);
  cancelSegment = cancel;
  try {
    await el.play();
  } catch {
    if (cancelSegment === cancel) {
      cancel();
      issue.value = "当前片段无法播放";
    }
  }
}
function add(file: File) {
  if (!props.canStage) {
    issue.value = tAgent("请移除附件后重试", "Remove an attachment and try again");
    return;
  }
  emit("stage", file);
}
async function frame() {
  if (busy.value || !(player.value instanceof HTMLVideoElement)) return;
  const id = generation;
  working.value = true;
  issue.value = "";
  try {
    const jpeg = await captureFrame(player.value);
    if (id === generation) add(jpeg);
  } catch (error) {
    if (id === generation) issue.value = error instanceof Error ? error.message : "无法提取画面";
  } finally {
    if (id === generation) working.value = false;
  }
}
async function appendCaptions() {
  const el = captions.value;
  const file = el?.files?.[0];
  if (el) el.value = "";
  if (!file || busy.value || !valid.value) return;
  if (file.size > 1048576) {
    issue.value = "字幕文件不能超过 1 MiB";
    return;
  }
  const id = generation;
  working.value = true;
  issue.value = "";
  try {
    const bytes = await file.arrayBuffer();
    if (id !== generation) return;
    const value = captionExcerpt(
      new TextDecoder("utf-8", { fatal: true }).decode(bytes),
      start.value,
      end.value,
    );
    const next = insertExcerpt(note.value, value);
    if (next.length > 16000) throw new Error("笔记超过 16000 个字符，请缩短选区");
    note.value = next;
  } catch (error) {
    if (id === generation)
      issue.value =
        error instanceof TypeError
          ? "请使用 UTF-8 字幕文件"
          : error instanceof Error
            ? error.message
            : "无法读取字幕";
  } finally {
    if (id === generation) working.value = false;
  }
}
function append() {
  if (busy.value) return;
  try {
    emit("append", insertExcerpt(props.draft, note.value));
  } catch (error) {
    issue.value = error instanceof Error ? error.message : "请检查选区内容";
  }
}
function pause() {
  cancelSegment?.();
  cancelSegment = undefined;
  player.value?.pause();
}
function hide() {
  if (document.hidden) pause();
}
if (props.initial) load(props.initial);
onMounted(() => document.addEventListener("visibilitychange", hide));
onBeforeUnmount(() => {
  document.removeEventListener("visibilitychange", hide);
  release();
});
</script>
<template>
  <FormModal
    open
    title="音视频与语音"
    confirm-text="插入草稿"
    :confirm-disabled="busy || !note.trim()"
    @confirm="append"
    @reset="reset"
    @cancel="emit('cancel')"
  >
    <div class="dw-single-form-stack">
      <p class="dw-modal-lead">
        {{
          tAgent(
            "播放和听写在本机进行。画面会自动添加到草稿，音视频原件仅保存到私有存储。",
            "Playback and dictation stay on this device. Frames attach to the draft. Original media is saved privately.",
          )
        }}
      </p>
      <div class="dw-source-range">
        <input
          ref="fileInput"
          hidden
          type="file"
          :accept="mediaAccept"
          aria-label="本地音视频文件"
          @change="pick"
        />
        <button type="button" class="button" :disabled="busy" @click="fileInput?.click()">
          选音视频
        </button>
        <button v-if="selected" class="button" type="button" :disabled="busy" @click="release">
          移除媒体
        </button>
        <button v-else type="button" class="button" :disabled="busy" @click="record">
          开始录音
        </button>
        <span v-if="!selected" class="dw-modal-lead">单文件 32 MiB 以内，录音最长 2 分钟</span>
      </div>
      <template v-if="selected">
        <span class="dw-media-name">{{ selected.name }}</span>
        <component
          :is="video ? 'video' : 'audio'"
          :key="url"
          ref="player"
          class="dw-media-player"
          controls
          playsinline
          preload="auto"
          :src="url"
          :disable-remote-playback="true"
          :disable-picture-in-picture="true"
          @loadedmetadata="metadata"
          @durationchange="metadata"
          @timeupdate="tick"
          @play="checkPlaying"
          @error="mediaError"
        />
        <div class="dw-source-range">
          <span class="dw-mono">{{ elapsed(position) }}</span>
          <button
            type="button"
            v-if="video"
            class="button"
            :disabled="busy || !ready || !canStage"
            @click="frame"
          >
            {{ tAgent("将当前帧添加到草稿", "Attach frame") }}
          </button>
          <button
            type="button"
            v-if="!initial || selected !== initial"
            class="button"
            :disabled="busy || !ready || !canStage"
            @click="add(selected)"
          >
            {{ tAgent("保存原件", "Save original") }}
          </button>
        </div>
        <template v-if="duration">
          <div class="dw-source-range">
            <button type="button" class="button" :disabled="busy" @click="mark('start')">
              设起点
            </button>
            <button type="button" class="button" :disabled="busy" @click="mark('end')">
              设终点
            </button>
            <button type="button" class="button" :disabled="busy || !valid" @click="playSegment">
              播放选区
            </button>
            <input
              ref="captions"
              type="file"
              hidden
              accept=".vtt,.srt"
              aria-label="选区字幕文件"
              @change="appendCaptions"
            />
            <button
              type="button"
              class="button"
              :disabled="busy || !valid"
              @click="captions?.click()"
            >
              导入选区字幕
            </button>
          </div>
          <p class="dw-modal-lead">
            {{ elapsed(start) }} – {{ elapsed(end) }} ·
            {{ valid ? "导入与选区相交的整段字幕，请核对边界和隐私" : "终点必须晚于起点" }}
          </p>
        </template>
      </template>
      <div class="dw-source-range">
        <template v-if="!capturing">
          <select
            v-model="lang"
            class="dw-compact-select"
            aria-label="听写语言"
            :disabled="working"
          >
            <option value="zh-CN">普通话</option>
            <option value="en-US">英语</option>
          </select>
          <button
            class="button"
            type="button"
            :disabled="working"
            @click="
              pause();
              dictate();
            "
          >
            本机听写
          </button>
          <button
            v-if="lang === downloadable"
            class="button"
            type="button"
            :disabled="working"
            @click="dictate(true)"
          >
            联网安装所选语言包
          </button>
        </template>
        <template v-else>
          <span role="status"
            >{{ status }}
            <template v-if="mode === 'listening' || mode === 'recording'"
              >{{ seconds }} / 120 秒</template
            ></span
          >
          <button
            v-if="mode === 'listening' || mode === 'recording'"
            class="button"
            type="button"
            @click="finish"
          >
            结束
          </button>
          <button v-if="mode !== 'installing'" class="button" type="button" @click="clear">
            停止并丢弃未完成内容
          </button>
        </template>
      </div>
      <p class="dw-modal-lead">
        听写使用麦克风，需本机语言包。音视频文件可配合 UTF-8 的 SRT 或 VTT 字幕，最大 1 MiB。
      </p>
      <label class="dw-field">
        <span class="dw-field-label">核对笔记和听写 · {{ note.length }} / 16000</span>
        <textarea
          v-model="note"
          class="dw-media-note"
          rows="5"
          maxlength="16000"
          :disabled="busy"
          placeholder="输入笔记，或使用听写和选区字幕"
        />
      </label>
      <button type="button" class="button" @click="emit('cancel')">返回附件</button>
    </div>
  </FormModal>
</template>
<style scoped>
.dw-media-note {
  width: 100%;
  min-height: 90px;
  padding: 8px 10px;
  resize: vertical;
  color: var(--text-strong);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}
.dw-media-player {
  width: 100%;
  max-height: min(32vh, 320px);
  display: block;
}
.dw-media-name {
  overflow-wrap: anywhere;
}
</style>
