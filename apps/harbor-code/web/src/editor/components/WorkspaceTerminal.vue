<script setup lang="ts">
import { useAppFeedback, type DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import { Terminal } from "@xterm/xterm";
import { FitAddon } from "@xterm/addon-fit";
import "@xterm/xterm/css/xterm.css";
import { ChevronDown, RotateCw, Trash2 } from "lucide-vue-next";
import { computed, onMounted, onBeforeUnmount, ref, watch, nextTick } from "vue";
import {
  startTerminal,
  type TerminalTarget,
  type TerminalPhase,
} from "../helpers/workspaceTerminal";

import { purposes } from "../helpers/runProfiles";

import { useEditorText } from "../workspace/layout";
import DebugControls from "./DebugControls.vue";
import {
  verifyDebug,
  debugSource,
  markerCommand,
  type DebugReader,
  type TerminalLaunch,
  type MarkerRequest,
} from "../helpers/debugSession";
import type { DebugSources } from "../helpers/debugSources";
const props = defineProps<{
  reader?: DebugReader;
  debugSources?: DebugSources;
  dirty?: boolean;
  target: TerminalTarget;
  api: Pick<DesktopDevWorkbench, "workspaceTerminal" | "containerTerminal">;
  visible: boolean;
  launch?: TerminalLaunch;
}>();
const emit = defineEmits<{
  hide: [];
  close: [];
  focusPort: [port: number];
  "reveal-debug": [location: { path: string; line: number }];
}>();
const heading = computed(() => {
  const launch = props.launch;
  if (props.target.container)
    return props.target.container.transport === "ssh" ? "远程 SSH 容器" : "本机容器";
  if (!launch) return "本地终端";
  if (launch.purpose === "debug")
    return launch.engine === "node"
      ? "Node 调试"
      : launch.engine === "gdb"
        ? "GDB 调试"
        : "Python 调试";
  return purposes[launch.purpose];
});
const pending = ref(!!props.launch);
const checking = ref(false);
const feedback = useAppFeedback();
const t = useEditorText();
const blocked = ref(false);
const entry = computed(() =>
  props.launch?.purpose === "debug"
    ? debugSource(props.debugSources, props.target.root, props.launch.path)
    : undefined,
);
const sent = ref(new Set<number>());
let attempt = 0;
watch(
  () => [
    props.visible,
    props.dirty,
    props.reader,
    props.launch,
    props.target.root,
    props.target.id,
    props.debugSources,
  ],
  () => {
    attempt++;
  },
  { flush: "sync" },
);
async function approve() {
  const launch = props.launch;
  if (
    !props.visible ||
    !pending.value ||
    phase.value !== "ready" ||
    !launch ||
    !port ||
    !term ||
    checking.value ||
    blocked.value
  )
    return;
  if (launch.purpose === "debug") {
    if (!props.reader || props.dirty) return;
    const current = ++attempt;
    checking.value = true;
    try {
      await verifyDebug(props.reader, props.target.root, launch, props.debugSources);
    } catch (reason) {
      if (current === attempt) {
        blocked.value = true;
        void feedback.notifyError(
          reason,
          t("核对入口失败，请重新预览", "Could not verify the entry point. Preview it again."),
        );
      }
      return;
    } finally {
      checking.value = false;
    }
    if (current !== attempt || phase.value !== "ready" || props.launch !== launch) return;
  }
  pending.value = false;
  term.options.disableStdin = false;
  port.input(launch.line + "\r");
  scheduleFit();
  term.focus();
}
function sendDebug(command: string) {
  if (
    !command ||
    !props.reader ||
    !props.visible ||
    props.launch?.purpose !== "debug" ||
    pending.value ||
    phase.value !== "ready"
  )
    return;
  attempt++;
  port?.input(command + "\r");
  term?.focus();
}

async function sendChecked(request?: MarkerRequest) {
  const { launch, reader, debugSources, target } = props;
  if (
    !reader ||
    !props.visible ||
    launch?.purpose !== "debug" ||
    (!request && launch.engine !== "gdb") ||
    pending.value ||
    phase.value !== "ready" ||
    checking.value ||
    props.dirty ||
    !port
  )
    return;
  const current = ++attempt;
  checking.value = true;
  try {
    let command: string;
    if (request) {
      command = await markerCommand(reader, target.root, launch, debugSources, request, sent.value);
    } else {
      await verifyDebug(reader, target.root, launch, debugSources);
      command = "start";
    }
    if (current !== attempt || phase.value !== "ready") {
      void feedback.tip.warning(
        t("状态已变化，未发送调试命令", "State changed. The debug command was not sent."),
      );
      return;
    }
    if (!port.input(command + "\r"))
      throw Error(
        t(
          "未能发送调试命令，请检查终端连接",
          "Could not send the debug command. Check the terminal connection.",
        ),
      );
    if (request) {
      if (request.action === "apply") sent.value.add(request.line);
      else sent.value.delete(request.line);
      void feedback.tip.info(
        request.action === "apply"
          ? t(
              `已发送第 ${request.line} 行的断点命令，请核对断点列表`,
              `Sent a breakpoint command for line ${request.line}. Check the breakpoint list.`,
            )
          : t(
              `已请求清除第 ${request.line} 行断点，请核对断点列表`,
              `Requested removal of the breakpoint on line ${request.line}. Check the list.`,
            ),
      );
    } else {
      void feedback.tip.info(
        t("已发送启动命令，请核对终端输出", "Start command sent. Check terminal output."),
      );
    }
    term?.focus();
  } catch (reason) {
    if (current === attempt)
      void feedback.notifyError(
        reason,
        t(
          "无法核对文件，请检查入口和读取权限",
          "Could not verify the file. Check the entry point and read access.",
        ),
      );
  } finally {
    checking.value = false;
  }
}

function revealDebug(line: number) {
  const source = entry.value;
  if (props.visible && props.reader && source?.lines.includes(line))
    emit("reveal-debug", { path: source.path, line });
}
const host = ref<HTMLDivElement>();

const phase = ref<TerminalPhase>("connecting");
const notice = ref(t("正在连接…", "Connecting…"));
let port: ReturnType<typeof startTerminal> | undefined;
let term: Terminal | undefined;
let fit: FitAddon | undefined;
let observer: ResizeObserver | undefined;
let theme: MutationObserver | undefined;
let frame = 0;

function scheduleFit() {
  cancelAnimationFrame(frame);
  frame = requestAnimationFrame(() => {
    if (!props.visible || !host.value?.clientWidth || !host.value.clientHeight) return;
    fit?.fit();
  });
}
function syncTheme() {
  if (!host.value || !term) return;
  const colors = getComputedStyle(host.value);
  term.options.theme = {
    background: colors.backgroundColor,
    foreground: colors.color,
    cursor: colors.color,
    selectionBackground: colors.borderTopColor,
  };
}
function connect() {
  if (!host.value || !term) return;
  port?.dispose();
  term.reset();
  phase.value = "connecting";
  notice.value = t("正在连接…", "Connecting…");
  const active = term;
  port = startTerminal(props.target, props.api, {
    output: (text) => active.write(text),
    size: () => ({
      cols: Math.max(10, Math.min(1000, active.cols)),
      rows: Math.max(2, Math.min(500, active.rows)),
    }),
    error: (message) => {
      notice.value = t("已断开", "Disconnected");
      void feedback.tip.error(message);
    },
    state: (value, message) => {
      phase.value = value;
      notice.value = message;
      if (value === "ready" && props.visible && !pending.value && document.hasFocus())
        active.focus();
    },
  });
}
watch(
  () => props.visible,
  async (visible) => {
    if (!visible) return;
    await nextTick();
    scheduleFit();
    if (document.hasFocus()) term?.focus();
  },
);
onMounted(() => {
  if (!host.value) return;
  term = new Terminal({
    disableStdin: pending.value,
    fontSize: 13,
    fontFamily: getComputedStyle(host.value).fontFamily,
    scrollback: 4000,
    cursorBlink: !window.matchMedia("(prefers-reduced-motion: reduce)").matches,
    minimumContrastRatio: 4.5,
  });
  fit = new FitAddon();
  term.loadAddon(fit);
  term.open(host.value);
  syncTheme();
  fit.fit();
  term.onResize(() => port?.resize());
  term.onData((data) => {
    if (!pending.value) {
      attempt++;
      port?.input(data);
    }
  });
  observer = new ResizeObserver(scheduleFit);
  observer.observe(host.value);
  theme = new MutationObserver(syncTheme);
  theme.observe(document.documentElement, {
    attributes: true,
    attributeFilter: ["style", "data-theme"],
  });
  connect();
});
onBeforeUnmount(() => {
  attempt++;
  observer?.disconnect();
  theme?.disconnect();
  cancelAnimationFrame(frame);
  port?.dispose();
  term?.dispose();
});
</script>
<template>
  <section
    v-show="visible"
    class="dw-pty"
    :aria-label="launch ? '运行终端' : '工作区终端'"
    :data-testid="launch ? 'run-terminal' : 'workspace-terminal'"
  >
    <header :class="{ 'container-header': !!target.container }">
      <strong>{{ heading }}</strong>
      <template v-if="target.container">
        <bdi
          class="dw-truncate container-host"
          :title="target.container.host"
          data-testid="container-host"
          >{{ target.container.host }}</bdi
        >
        <span :title="target.container.containerId">{{
          target.container.containerId.slice(0, 12)
        }}</span>
      </template>
      <slot />
      <button
        v-if="launch?.port && !pending"
        type="button"
        class="button"
        data-testid="focus-run-port"
        title="在端口中心核对监听进程后选择预览"
        @click="emit('focusPort', launch.port)"
      >
        查看端口 {{ launch.port }}
      </button>
      <span class="dw-mono dw-truncate" :title="target.container?.directory ?? target.root">{{
        launch?.purpose === "debug" ? launch.path : (target.container?.directory ?? target.root)
      }}</span>
      <span role="status" :data-phase="phase">{{ notice }}</span>
      <small>{{ target.container?.transport === "ssh" ? "不自动同步" : "切换工作区会断开" }}</small>
      <button
        v-if="!launch && !target.container && phase === 'closed'"
        class="button"
        type="button"
        @click="connect"
      >
        <RotateCw :size="14" />重新连接
      </button>
      <button class="button" type="button" title="收起并保留连接" @click="emit('hide')">
        <ChevronDown :size="16" />
      </button>
      <button class="button" type="button" title="断开并关闭终端" @click="emit('close')">
        <Trash2 :size="14" />
      </button>
    </header>
    <div v-if="launch && pending" class="dw-run-review">
      <pre class="dw-mono">{{ launch.line }}</pre>
      <div>
        <span
          >核对下方为兼容 POSIX 的 Shell
          提示符。将使用本机账号，命令可能写入历史。关闭此终端可取消。</span
        >
        <button
          type="button"
          class="button primary"
          data-testid="approve-run"
          :title="
            launch.purpose === 'debug' && dirty
              ? t('请先保存编辑器中的修改', 'Save your changes first')
              : undefined
          "
          :disabled="
            phase !== 'ready' || checking || !!blocked || (launch.purpose === 'debug' && dirty)
          "
          @click="approve"
        >
          {{ checking ? "正在核对…" : launch.purpose === "debug" ? "确认调试" : "确认运行" }}
        </button>
      </div>
    </div>
    <DebugControls
      v-if="launch?.purpose === 'debug' && !pending && phase === 'ready'"
      :engine="launch.engine"
      :lines="entry?.lines ?? []"
      :sent="sent"
      :checking="checking"
      :dirty="dirty"
      @marker="sendChecked"
      @start="sendChecked()"
      @reveal="revealDebug"
      @send="sendDebug"
    />
    <div class="dw-pty-screen" ref="host" />
  </section>
</template>
<style scoped>
.dw-pty {
  display: flex;
  flex-direction: column;
  min-width: 0;
  flex: 1;
  min-height: 160px;
  border-top: 1px solid var(--border-strong);
  background: var(--surface);
}
.dw-pty header {
  display: flex;
  gap: 8px;
  align-items: center;
  flex: none;
  min-height: 36px;
  flex-wrap: wrap;
  padding: 4px 8px;
  background: var(--surface-muted);
  font-size: 12px;
}
.dw-pty .container-host {
  max-width: 23%;
  min-width: 0;
}
.dw-pty .container-header [role="status"] {
  white-space: normal;
  max-width: 24%;
  line-height: 15px;
}
.dw-pty header strong,
.dw-pty [role="status"],
.dw-pty small {
  white-space: nowrap;
}
.dw-pty header .button,
.dw-pty header :slotted(.button) {
  height: 28px;
  padding: 0 7px;
  gap: 4px;
}
.dw-pty header small {
  color: var(--text-muted);
  font-size: 12px;
}
.dw-pty .dw-mono {
  flex: 1;
  min-width: 0;
}
.dw-pty-screen {
  min-height: 0;
  flex: 1;
  margin: 5px 8px;
  background: var(--surface);
  color: var(--text-strong);
  font-family: var(--font-mono);
  border-color: var(--accent-subtle);
  overflow: hidden;
}
.dw-pty [data-phase="closed"] {
  color: var(--text-muted);
}
@media (max-width: 740px) {
  .dw-pty header small {
    display: none;
  }
}
.dw-run-review {
  padding: 6px 10px;
  display: flex;
  flex-direction: column;
  gap: 5px;
  max-height: 56%;
  overflow: auto;
  font-size: 12px;
  color: var(--text-muted);
  border-bottom: 1px solid var(--border-strong);
}
.dw-run-review pre {
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  color: var(--text-strong);
  overflow: auto;
  margin: 0;
  min-height: 18px;
  font-size: 13px;
  user-select: text;
}
.dw-run-review > div {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}
.dw-run-review .button {
  flex: none;
  height: 28px;
}
</style>
