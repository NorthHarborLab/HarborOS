<script setup lang="ts">
import { t } from "../i18n";
import { feedback } from "../desktop";
import type {
  DesktopHostDockerContainerItem,
  DesktopHostDockerExecTicketInput,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { FitAddon } from "@xterm/addon-fit";
import { Terminal } from "@xterm/xterm";
import { RotateCw, Terminal as TerminalIcon } from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, ref, watch } from "vue";
import { CONTAINER_EXEC_SHELLS } from "../definitions/constants";
import type { SemanticTone, TerminalSessionState } from "../definitions/types";
import { errorMessage, isUserCancelledError } from "../helpers";
import {
  clampTerminalCols,
  clampTerminalRows,
  encodeTerminalInputFrame,
  encodeTerminalPingFrame,
  encodeTerminalResizeFrame,
  getXtermTheme,
  parseTerminalServerFrame,
} from "../terminalProtocol";

const props = defineProps<{
  open: boolean;
  container?: DesktopHostDockerContainerItem;
  themeMode: "light" | "dark";
  openTerminal: (
    containerId: string,
    containerName: string,
    input: DesktopHostDockerExecTicketInput,
  ) => Promise<WebSocket>;
}>();

const emit = defineEmits<{
  close: [];
}>();

const hostEl = ref<HTMLElement>();
const selectedShell = ref<string>("/bin/sh");
const execUser = ref("");
const execCwd = ref("");
const sessionState = ref<TerminalSessionState>("idle");
const statusMessage = ref("");
const dims = ref({ cols: 120, rows: 32 });

let term: Terminal | undefined;
let fitAddon: FitAddon | undefined;
let socket: WebSocket | undefined;
let resizeObserver: ResizeObserver | undefined;
let resizeRaf: number | undefined;
let pingTimer: number | undefined;
let connectSeq = 0;

const statusTone = computed<SemanticTone>(() => {
  switch (sessionState.value) {
    case "connected":
      return "success";
    case "connecting":
      return "info";
    case "exited":
      return "warning";
    case "error":
      return "danger";
    default:
      return "neutral";
  }
});

const statusLabel = computed(() => {
  switch (sessionState.value) {
    case "connecting":
      return t("正在建立连接…");
    case "connected":
      return t("已连接 PTY");
    case "exited":
      return statusMessage.value || t("会话已退出");
    case "error":
      return t("连接异常");
    default:
      return t("未连接");
  }
});

watch(
  () => props.themeMode,
  (mode) => {
    if (term) {
      term.options.theme = getXtermTheme(mode);
    }
  },
);

function closeSocketOnly(): void {
  if (pingTimer !== undefined) {
    window.clearInterval(pingTimer);
    pingTimer = undefined;
  }
  if (socket) {
    const active = socket;
    socket = undefined;
    active.onopen = null;
    active.onmessage = null;
    active.onerror = null;
    active.onclose = null;
    if (active.readyState === WebSocket.OPEN || active.readyState === WebSocket.CONNECTING) {
      try {
        active.close(1000, "client_closed");
      } catch {
        // Ignore teardown close error
      }
    }
  }
}

function disposeTerminalAll(): void {
  connectSeq++;
  closeSocketOnly();
  if (resizeRaf !== undefined) {
    window.cancelAnimationFrame(resizeRaf);
    resizeRaf = undefined;
  }
  resizeObserver?.disconnect();
  resizeObserver = undefined;
  fitAddon = undefined;
  if (term) {
    term.dispose();
    term = undefined;
  }
  sessionState.value = "idle";
  statusMessage.value = "";
}

function syncFitAndResize(): void {
  if (!term || !fitAddon || !hostEl.value) return;
  if (hostEl.value.clientWidth < 40 || hostEl.value.clientHeight < 40) return;
  try {
    fitAddon.fit();
    const cols = clampTerminalCols(term.cols);
    const rows = clampTerminalRows(term.rows);
    dims.value = { cols, rows };
    if (socket && socket.readyState === WebSocket.OPEN) {
      socket.send(encodeTerminalResizeFrame(cols, rows));
    }
  } catch {
    // Fit may skip while hidden
  }
}

function scheduleFit(): void {
  if (resizeRaf !== undefined) window.cancelAnimationFrame(resizeRaf);
  resizeRaf = window.requestAnimationFrame(() => {
    resizeRaf = undefined;
    syncFitAndResize();
  });
}

function ensureTerminalMounted(): boolean {
  if (!hostEl.value) return false;
  if (!term) {
    term = new Terminal({
      cursorBlink: true,
      fontSize: 13,
      lineHeight: 1.25,
      fontFamily:
        '"Cascadia Code", "JetBrains Mono", Consolas, "SFMono-Regular", ui-monospace, monospace',
      theme: getXtermTheme(props.themeMode),
      convertEol: false,
      scrollback: 5000,
    });
    fitAddon = new FitAddon();
    term.loadAddon(fitAddon);
    term.open(hostEl.value);
    term.onData((data) => {
      if (socket && socket.readyState === WebSocket.OPEN) {
        socket.send(encodeTerminalInputFrame(data));
      }
    });
    resizeObserver = new ResizeObserver(() => {
      scheduleFit();
    });
    resizeObserver.observe(hostEl.value);
  }
  syncFitAndResize();
  return true;
}

async function connectSession(): Promise<void> {
  const target = props.container;
  if (!target || !props.open) return;

  await nextTick();
  if (!ensureTerminalMounted() || !term) return;

  const mySeq = ++connectSeq;
  closeSocketOnly();
  term.reset();
  sessionState.value = "connecting";
  statusMessage.value = "";

  const cols = clampTerminalCols(term.cols || 120);
  const rows = clampTerminalRows(term.rows || 32);
  dims.value = { cols, rows };

  const ticketInput: DesktopHostDockerExecTicketInput = {
    shell: selectedShell.value,
    cols,
    rows,
  };
  if (execUser.value.trim()) ticketInput.user = execUser.value.trim();
  if (execCwd.value.trim()) ticketInput.cwd = execCwd.value.trim();

  let ws: WebSocket;
  try {
    ws = await props.openTerminal(target.id, target.name, ticketInput);
  } catch (error) {
    if (mySeq !== connectSeq) return;
    if (isUserCancelledError(error)) {
      sessionState.value = "idle";
      statusMessage.value = t("已取消 Sudo 提权，终端未建立连接");
      term.writeln(t("\r\n[MistyBerry] 已取消 Sudo 提权验证。点击上方「重连终端」可再次发起连接。"));
      return;
    }
    const msg = errorMessage(error, t("签发容器交互式终端票据失败"));
    sessionState.value = "error";
    statusMessage.value = msg;
    term.writeln(`\r\n[MistyBerry] ${msg}`);
    void feedback.tip.error(
      `${msg} ${t("（若目标极简镜像未安装 `/bin/bash`，请切换至 `/bin/sh` 重试）")}`,
    );
    return;
  }

  if (mySeq !== connectSeq || !props.open) {
    ws.close();
    return;
  }
  ws.binaryType = "arraybuffer";
  socket = ws;

  ws.onopen = () => {
    if (mySeq !== connectSeq) return;
    sessionState.value = "connected";
    syncFitAndResize();
    term?.focus();
    pingTimer = window.setInterval(() => {
      if (socket === ws && ws.readyState === WebSocket.OPEN) {
        ws.send(encodeTerminalPingFrame());
      }
    }, 20_000);
  };

  ws.onmessage = (event) => {
    if (mySeq !== connectSeq) return;
    if (event.data instanceof ArrayBuffer) {
      term?.write(new Uint8Array(event.data));
      return;
    }
    if (typeof event.data !== "string") return;
    const frame = parseTerminalServerFrame(event.data);
    if (!frame) return;

    switch (frame.type) {
      case "ready":
        sessionState.value = "connected";
        statusMessage.value = frame.shell ? `Shell: ${frame.shell}` : "";
        syncFitAndResize();
        term?.focus();
        break;
      case "output":
        if (sessionState.value === "connecting") {
          sessionState.value = "connected";
        }
        term?.write(frame.data);
        break;
      case "exit":
        sessionState.value = "exited";
        statusMessage.value = t("进程已退出 (code {0})", frame.exitCode ?? 0);
        term?.writeln(
          t("\r\n\r\n[MistyBerry] 容器 Shell 会话已结束（退出码: {0}）", frame.exitCode ?? 0),
        );
        closeSocketOnly();
        break;
      case "error":
        sessionState.value = "error";
        statusMessage.value = frame.message;
        term?.writeln(t("\r\n[MistyBerry 错误] {0}", frame.message));
        void feedback.tip.error(
          `${frame.message} ${t("（若目标极简镜像未安装 `/bin/bash`，请切换至 `/bin/sh` 重试）")}`,
        );
        break;
      case "pong":
        break;
    }
  };

  ws.onerror = () => {
    if (mySeq !== connectSeq) return;
    if (sessionState.value !== "exited" && sessionState.value !== "error") {
      sessionState.value = "error";
      statusMessage.value = statusMessage.value || t("终端 WebSocket 连接中断");
      void feedback.tip.error(statusMessage.value);
    }
  };

  ws.onclose = () => {
    if (mySeq !== connectSeq) return;
    if (pingTimer !== undefined) {
      window.clearInterval(pingTimer);
      pingTimer = undefined;
    }
    if (sessionState.value === "connected" || sessionState.value === "connecting") {
      sessionState.value = "exited";
      statusMessage.value = t("连接已关闭");
    }
  };
}

function switchShell(shell: string): void {
  if (selectedShell.value === shell && sessionState.value === "connected") return;
  selectedShell.value = shell;
  void connectSession();
}

watch(
  () => [props.open, props.container?.id] as const,
  async ([open]) => {
    if (!open) {
      disposeTerminalAll();
      return;
    }
    selectedShell.value = "/bin/sh";
    execUser.value = "";
    execCwd.value = "";
    await nextTick();
    void connectSession();
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  disposeTerminalAll();
});
</script>

<template>
  <FormModal
    :open="open"
    :title="container ? t('容器交互终端 — {0}', container.name) : t('容器交互终端')"
    :maximizable="true"
    :show-reset="false"
    :confirm-text="t('关闭终端')"
    class="hd-terminal-modal"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <template #title-extra>
      <span class="hd-status-pill" :data-tone="statusTone">
        {{ statusLabel }}
      </span>
      <span class="hd-mini-tag hd-mono hd-num">{{ dims.cols }} × {{ dims.rows }}</span>
    </template>

    <div class="hd-exec-shell">
      <div class="hd-exec-toolbar">
        <div class="hd-pills" role="group" :aria-label="t('选择容器 Shell')">
          <button
            v-for="sh in CONTAINER_EXEC_SHELLS"
            :key="sh"
            type="button"
            class="hd-pill hd-mono"
            :class="{ active: selectedShell === sh }"
            :disabled="sessionState === 'connecting'"
            @click="switchShell(sh)"
          >
            <TerminalIcon :size="14" />
            {{ sh }}
          </button>
        </div>

        <input
          v-model="execUser"
          type="text"
          class="hd-exec-inline-input"
          :placeholder="t('用户 (默认)')"
          :aria-label="t('执行用户')"
          @keydown.enter.prevent="connectSession"
        />

        <input
          v-model="execCwd"
          type="text"
          class="hd-exec-inline-input"
          :placeholder="t('工作目录 (默认)')"
          :aria-label="t('工作目录')"
          @keydown.enter.prevent="connectSession"
        />

        <button
          type="button"
          class="button"
          :disabled="sessionState === 'connecting'"
          @click="connectSession"
        >
          <RotateCw :size="14" :class="{ 'hd-spin': sessionState === 'connecting' }" />
          {{ t("重连终端") }}
        </button>

        <span v-if="container" class="hd-muted hd-mono hd-truncate" style="margin-left: auto">
          {{ container.image }} ({{ container.shortId }})
        </span>
      </div>

      <div ref="hostEl" class="hd-xterm-host" data-testid="docker-xterm-host" />
    </div>
  </FormModal>
</template>
