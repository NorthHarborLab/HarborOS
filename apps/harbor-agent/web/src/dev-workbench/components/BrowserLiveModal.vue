<script setup lang="ts">
import { handleEnter } from "../helpers/keyboard";
import type {
  DesktopDevBrowserPlan,
  DesktopDevBrowserReport,
  DesktopDevLiveAction,
  DesktopDevLiveResult,
  DesktopDevWorkbench,
} from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import {
  ArrowDown,
  ArrowUp,
  EyeOff,
  MousePointer2,
  MapPin,
  Video,
  Play,
  Pause,
} from "lucide-vue-next";
import { ref, computed, onMounted, onBeforeUnmount, shallowRef } from "vue";
import { saveDownload } from "../helpers/attachments";
import { browserLogEntry, browserPoint, verifyLiveStep } from "../helpers/browserLive";
import { stepLabels } from "../helpers/browserPreview";
import { useBrowserRecording } from "../useBrowserRecording";
const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "liveBrowser">;
  workspaceId: string;
  session: { id: string; first: DesktopDevLiveResult; plan: DesktopDevBrowserPlan };
}>();
const emit = defineEmits<{ end: [report?: DesktopDevBrowserReport, message?: string] }>();
const current = shallowRef(props.session.first);
const frame = computed(() => current.value.frame);
const next = computed(() => props.session.plan.steps[frame.value?.completed ?? 0]);
const surface = ref<HTMLCanvasElement>();
const mode = ref<"view" | "control" | "pin">("view");
const hidden = ref(false),
  acting = ref(false),
  playing = ref(false),
  ready = ref(false);
const text = ref(""),
  hint = ref("");
const pins = ref<{ x: number; y: number }[]>([]);
const { recording, available, notice, start, save, discard } = useBrowserRecording();
const trace: ReturnType<typeof browserLogEntry>[] = [];
const seconds = ref(180);
const since = performance.now();
let timer: number | undefined;
let ticker: number | undefined;
let pixels: ImageBitmap | undefined;
let inFlight: Promise<void> | undefined;
let disposed = false,
  ended = false;
const canSend = computed(() => !acting.value && !hidden.value && ready.value && !playing.value);
const canFinish = computed(() => canSend.value && !recording.value && !next.value);
function clear() {
  pixels?.close();
  pixels = undefined;
  ready.value = false;
  pins.value = [];
  text.value = "";
  surface.value?.getContext("2d")?.clearRect(0, 0, 1280, 800);
  discard();
}
function draw() {
  const canvas = surface.value;
  const context = canvas?.getContext("2d");
  if (!canvas || !context || !pixels || hidden.value) return;
  context.drawImage(pixels, 0, 0);
  const style = getComputedStyle(canvas);
  context.fillStyle = style.getPropertyValue("--accent");
  context.strokeStyle = style.getPropertyValue("--on-accent");
  context.lineWidth = 3;
  context.font = "bold 22px " + style.fontFamily;
  context.textAlign = "center";
  context.textBaseline = "middle";
  pins.value.forEach(({ x, y }, i) => {
    context.beginPath();
    context.arc(x, y, 19, 0, 2 * Math.PI);
    context.fill();
    context.stroke();
    context.save();
    context.fillStyle = context.strokeStyle;
    context.fillText(String(i + 1), x, y);
    context.restore();
  });
}
function skipFrame() {
  return disposed || ended || hidden.value || mode.value === "pin";
}
async function render(result: DesktopDevLiveResult) {
  const image = result.frame?.image;
  if (!image || skipFrame()) return;
  const bytes = Uint8Array.from(atob(image), (c) => c.charCodeAt(0));
  const bitmap = await createImageBitmap(new Blob([bytes], { type: "image/jpeg" }));
  if (bitmap.width !== 1280 || bitmap.height !== 800) {
    bitmap.close();
    throw new Error("页面尺寸发生变化");
  }
  if (skipFrame()) {
    bitmap.close();
    return;
  }
  pixels?.close();
  pixels = bitmap;
  draw();
  ready.value = true;
}
function stopRemote() {
  const { controlId, sequence } = current.value;
  return props.api
    .liveBrowser(props.workspaceId, props.session.id, { kind: "stop", controlId, sequence })
    .catch(() => undefined);
}
function end(report?: DesktopDevBrowserReport, message?: string) {
  if (disposed || ended) return;
  ended = true;
  window.clearTimeout(timer);
  clear();
  emit("end", report, message);
}
function schedule() {
  window.clearTimeout(timer);
  if (disposed || ended || acting.value) return;
  timer = window.setTimeout(
    () => {
      void request(playing.value ? { kind: "next" } : { kind: "frame" });
    },
    hidden.value ? 4000 : playing.value ? 1200 : 740,
  );
}
async function send(action: DesktopDevLiveAction) {
  const before = current.value;
  const started = performance.now();
  try {
    const result = await props.api.liveBrowser(props.workspaceId, props.session.id, {
      ...action,
      controlId: before.controlId,
      sequence: before.sequence,
    });
    verifyLiveStep(before, result, action);
    current.value = result;
    if (disposed || ended) return;
    if (!result.frame) {
      end(hidden.value || document.hidden ? undefined : (result.report ?? undefined));
      return;
    }
    if (action.kind !== "frame") {
      trace.push(
        browserLogEntry(
          action,
          result.frame.completed,
          performance.now() - started,
          result.frame.rejected,
        ),
      );
      hint.value = result.frame.rejected ? "请先点击普通文本框。密码和验证码输入框不可填写。" : "";
    }
    if (!next.value) playing.value = false;
    if (action.kind === "resume" && !document.hidden) hidden.value = false;
    if (action.kind === "resume" && document.hidden) pendingPause = true;
    await render(result);
  } catch {
    if (!disposed) {
      void stopRemote();
      end(undefined, "实时预览已中断或权限发生变化。请核对页面实际结果，避免重复提交。");
    }
  }
}
let pendingPause = false;
function hide() {
  hidden.value = true;
  playing.value = false;
  mode.value = "view";
  hint.value = "";
  clear();
}
function pause() {
  if (hidden.value) return;
  if (acting.value) {
    pendingPause = true;
    hide();
  } else void request({ kind: "pause" });
}
async function request(action: DesktopDevLiveAction) {
  if (disposed || ended || acting.value) return;
  window.clearTimeout(timer);
  const manual = action.kind !== "frame";
  if (manual) acting.value = true;
  if (action.kind === "pause") hide();
  try {
    if (inFlight) await inFlight;
    if (disposed || ended) return;
    inFlight = send(action);
    await inFlight;
  } finally {
    if (manual) acting.value = false;
    if (manual && pendingPause && !ended && !disposed) {
      pendingPause = false;
      void request({ kind: "pause" });
    } else schedule();
  }
}
function changeMode(value: "view" | "control" | "pin") {
  playing.value = false;
  mode.value = mode.value === value ? "view" : value;
  text.value = "";
  pins.value = [];
  hint.value = "";
  draw();
  schedule();
}
function play() {
  if (playing.value) {
    playing.value = false;
    schedule();
    return;
  }
  changeMode("view");
  playing.value = true;
  schedule();
}
function point(event: MouseEvent) {
  if (!surface.value || !canSend.value) return;
  const location = browserPoint(
    event.clientX,
    event.clientY,
    surface.value.getBoundingClientRect(),
  );
  if (!location) return;
  if (mode.value === "control") void request({ kind: "click", ...location });
  if (mode.value === "pin" && pins.value.length < 20) {
    pins.value.push(location);
    draw();
  }
}
function fill() {
  if (!canSend.value || mode.value !== "control") return;
  void request({ kind: "fill", text: text.value });
  text.value = "";
}
function capture() {
  if (!canSend.value || !surface.value) return;
  const snapshot = surface.value.toDataURL("image/png").split(",")[1];
  if (snapshot)
    saveDownload(
      "browser-annotated.png",
      Uint8Array.from(atob(snapshot), (c) => c.charCodeAt(0)),
    );
}
function exportLog() {
  saveDownload(
    "browser-actions.json",
    new TextEncoder().encode(JSON.stringify({ version: 1, actions: trace }, null, 2)),
  );
}
function finish() {
  if (canFinish.value)
    void request({
      kind: "finish",
      total: props.session.plan.steps.length,
      download: props.session.plan.steps.some((s) => s.kind === "download"),
    });
}
function visibility() {
  if (document.hidden) pause();
}
onMounted(async () => {
  document.addEventListener("visibilitychange", visibility);
  ticker = window.setInterval(() => {
    seconds.value = Math.max(0, 180 - Math.ceil((performance.now() - since) / 1000));
  }, 1000);
  try {
    if (document.hidden) {
      visibility();
      return;
    }
    await render(current.value);
    schedule();
  } catch {
    void stopRemote();
    end(undefined, "无法解码本次预览画面。");
  }
});
onBeforeUnmount(() => {
  disposed = true;
  document.removeEventListener("visibilitychange", visibility);
  window.clearTimeout(timer);
  window.clearInterval(ticker);
  clear();
  if (!ended) void Promise.resolve(inFlight).then(stopRemote);
});
</script>

<template>
  <FormModal
    :open="true"
    title="实时浏览器"
    :show-reset="false"
    :confirm-disabled="!canFinish"
    confirm-text="结束并查看报告"
    :busy="acting"
    busy-text="处理中…"
    @cancel="request({ kind: 'stop' })"
    @confirm="finish"
  >
    <div class="dw-single-form-stack live" data-testid="browser-live">
      <div class="line">
        <strong
          >{{
            hidden
              ? "隐私暂停"
              : playing
                ? "计划执行中"
                : mode === "control"
                  ? "人工接管"
                  : mode === "pin"
                    ? "定格标注"
                    : "实时查看"
          }}
          · {{ frame?.completed }} / {{ frame?.total }}</strong
        >
        <span>最多 {{ seconds }} 秒</span>
        <button
          class="button privacy"
          type="button"
          :disabled="hidden && acting"
          @click="hidden ? request({ kind: 'resume' }) : pause()"
        >
          <EyeOff :size="14" />{{ hidden ? "恢复画面" : "隐私暂停" }}
        </button>
      </div>
      <div v-if="hidden" class="shield" role="status">
        {{
          frame?.paused
            ? "暂停期间不截屏，不接受页面操作。"
            : "画面已隐藏，等待当前操作结束后暂停。"
        }}
      </div>
      <canvas
        v-show="!hidden"
        ref="surface"
        width="1280"
        height="800"
        :data-mode="mode"
        aria-label="开发页面实时画面"
        @click="point"
      />
      <template v-if="!hidden">
        <div class="line">
          <button
            class="button"
            type="button"
            :disabled="acting || !ready"
            :aria-pressed="mode === 'control'"
            @click="changeMode('control')"
          >
            <MousePointer2 :size="14" />{{ mode === "control" ? "退出接管" : "人工接管" }}
          </button>
          <button
            class="button"
            type="button"
            :disabled="acting || !ready"
            :aria-pressed="mode === 'pin'"
            @click="changeMode('pin')"
          >
            <MapPin :size="14" />{{ mode === "pin" ? "退出标注" : "定格标注" }}
          </button>
          <button
            v-if="available"
            class="button"
            type="button"
            :disabled="!ready"
            @click="recording ? save() : surface && start(surface)"
          >
            <Video :size="14" />{{ recording ? "停止并保存录像" : "录制画面" }}
          </button>
        </div>
        <div v-if="mode === 'control'" class="line">
          <button
            class="button"
            type="button"
            aria-label="向上滚动"
            :disabled="!canSend"
            @click="request({ kind: 'up' })"
          >
            <ArrowUp :size="14" />
          </button>
          <button
            class="button"
            type="button"
            aria-label="向下滚动"
            :disabled="!canSend"
            @click="request({ kind: 'down' })"
          >
            <ArrowDown :size="14" />
          </button>
          <label class="dw-field entry"
            ><span>点击画面中的普通输入框后填写</span
            ><input
              v-model="text"
              maxlength="1024"
              autocomplete="off"
              placeholder="请勿输入密码或验证码"
              @keydown="handleEnter($event, fill)"
          /></label>
          <button class="button" type="button" :disabled="!canSend" @click="fill">填写</button>
        </div>
        <div v-if="mode === 'pin'" class="line">
          <span>点击画面添加序号 · {{ pins.length }} / 20</span>
          <button
            class="button"
            type="button"
            :disabled="!pins.length"
            @click="
              pins.pop();
              draw();
            "
          >
            撤销标注
          </button>
          <button class="button" type="button" :disabled="!canSend" @click="capture">
            保存标注图
          </button>
        </div>
        <div v-if="next" class="line">
          <span class="target"
            >下一步 · {{ stepLabels[next.kind] }}
            <code class="dw-mono">{{ next.target }}</code></span
          >
          <button
            class="button"
            type="button"
            :disabled="!canSend || mode !== 'view'"
            @click="request({ kind: 'next' })"
          >
            执行一步
          </button>
          <button
            class="button"
            type="button"
            :disabled="!ready || mode !== 'view' || acting"
            @click="play"
          >
            <component :is="playing ? Pause : Play" :size="14" />{{
              playing ? "暂停计划" : "继续计划"
            }}
          </button>
        </div>
        <span v-else>计划已执行完毕，仍可接管页面或结束并查看报告。</span>
        <p class="dw-modal-lead">
          手动操作也会影响页面。输入控件已遮挡，其他内容可能含敏感信息。暂停或关闭会丢弃未保存的录像。
        </p>
        <span v-if="hint || notice" role="status">{{ hint || notice }}</span>
      </template>
    </div>
    <template #footer-actions
      ><button class="button" type="button" :disabled="acting || hidden" @click="exportLog">
        导出操作记录
      </button></template
    >
  </FormModal>
</template>

<style scoped>
.live {
  gap: 8px;
  font-size: 13px;
  font-variant-numeric: tabular-nums;
  overflow-wrap: anywhere;
  color: var(--text);
}
.line {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.privacy {
  margin-inline-start: auto;
}
.entry,
.target {
  flex: 1 1 160px;
  min-width: 0;
}
canvas,
.shield {
  display: block;
  width: 100%;
  max-width: max(320px, calc((100dvh - 395px) * 1.6));
  margin-inline: auto;
  height: auto;
  aspect-ratio: 8/5;
  background: var(--surface-muted);
  outline: 1px solid var(--border);
  border-radius: 6px;
}
canvas[data-mode="control"] {
  cursor: pointer;
}
canvas[data-mode="pin"] {
  cursor: crosshair;
}
.shield {
  display: grid;
  place-items: center;
}
.button[aria-pressed="true"] {
  color: var(--on-accent);
  background: var(--accent);
}
</style>
