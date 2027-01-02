<script setup lang="ts">
import { useAppFeedback, type DesktopTerminalTicket } from "@mistyberry/desktop-sdk";
import { FitAddon } from "@xterm/addon-fit";
import { Terminal } from "@xterm/xterm";
import { Fingerprint, RotateCw, ShieldAlert, Unplug, X } from "lucide-vue-next";
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { client } from "../api";
import {
  DEFAULT_TERMINAL_COLS,
  DEFAULT_TERMINAL_ROWS,
  TERMINAL_PING_INTERVAL_MS,
} from "../definitions/constants";
import { formatTerminalError, isUserCancelledError } from "../definitions/hostHelpers";
import {
  canSendTerminalInput,
  createInitialTerminalSessionState,
  decodeServerFrame,
  encodeClientFrame,
  reduceTerminalServerFrame,
  shouldSendResizeFrame,
  type TerminalSessionMachineState,
} from "../definitions/terminalProtocol";
import { getTerminalTheme, TERMINAL_FONT_FAMILY } from "../definitions/terminalTheme";
import type { ResolvedThemeMode, TerminalTabDescriptor } from "../definitions/types";
import { operationMessage } from "../operationMessages";

const props = defineProps<{
  tab: TerminalTabDescriptor;
  active: boolean;
  themeMode: ResolvedThemeMode;
  fontSize: number;
  issueTicket: (size: { cols: number; rows: number }) => Promise<DesktopTerminalTicket>;
}>();

const emit = defineEmits<{
  "state-change": [tabId: string, state: TerminalSessionMachineState];
  "request-reconnect": [tabId: string];
  "request-close": [tabId: string];
  "untrusted-host-key": [
    payload: {
      tabId: string;
      remoteHostId?: string;
      fingerprint: string | null;
      algorithm: string | null;
      mismatch: boolean;
      message: string;
    },
  ];
  "fingerprint-verified": [remoteHostId: string];
}>();

const feedback = useAppFeedback(client);

const viewportRef = ref<HTMLElement>();
const machineState = ref<TerminalSessionMachineState>(
  createInitialTerminalSessionState({
    title: props.tab.title,
    cols: props.tab.cols,
    rows: props.tab.rows,
    shell: props.tab.shell,
  }),
);

let terminal: Terminal | undefined;
let fitAddon: FitAddon | undefined;
let dataDisposable: { dispose(): void } | undefined;
let resizeObserver: ResizeObserver | undefined;
let fitRafId: number | undefined;
let activeSocket: WebSocket | undefined;
let pingTimer: number | undefined;
let connectGeneration = 0;
let lastSentSize = { cols: DEFAULT_TERMINAL_COLS, rows: DEFAULT_TERMINAL_ROWS };

function syncStateToParent(): void {
  emit("state-change", props.tab.id, { ...machineState.value });
}

function stopPingTimer(): void {
  if (pingTimer !== undefined) {
    window.clearInterval(pingTimer);
    pingTimer = undefined;
  }
}

function closeActiveSocket(reason = "client_close"): void {
  stopPingTimer();
  const ws = activeSocket;
  activeSocket = undefined;
  if (!ws) return;
  ws.onopen = null;
  ws.onmessage = null;
  ws.onerror = null;
  ws.onclose = null;
  if (ws.readyState === WebSocket.OPEN || ws.readyState === WebSocket.CONNECTING) {
    try {
      ws.close(1000, reason);
    } catch {
      // Ignore browser close race errors when socket is already closing.
    }
  }
}

function sendResizeIfNeeded(force = false): void {
  if (!terminal) return;
  const nextSize = { cols: terminal.cols, rows: terminal.rows };
  if (nextSize.cols < 10 || nextSize.rows < 2) return;
  if (machineState.value.cols !== nextSize.cols || machineState.value.rows !== nextSize.rows) {
    machineState.value = {
      ...machineState.value,
      cols: nextSize.cols,
      rows: nextSize.rows,
    };
    syncStateToParent();
  }
  if (!activeSocket || activeSocket.readyState !== WebSocket.OPEN) return;
  if (force || shouldSendResizeFrame(lastSentSize, nextSize)) {
    lastSentSize = nextSize;
    activeSocket.send(encodeClientFrame({ type: "resize", ...nextSize }));
  }
}

function performFit(forceSend = false): void {
  const container = viewportRef.value;
  if (!props.active || !container || !terminal || !fitAddon) return;
  if (container.clientWidth < 32 || container.clientHeight < 24) return;
  try {
    fitAddon.fit();
    sendResizeIfNeeded(forceSend);
  } catch {
    // FitAddon can throw if called while detached during rapid tab close.
  }
}

function scheduleFit(forceSend = false): void {
  if (fitRafId !== undefined) {
    window.cancelAnimationFrame(fitRafId);
  }
  fitRafId = window.requestAnimationFrame(() => {
    fitRafId = undefined;
    performFit(forceSend);
  });
}

async function connectSession(): Promise<void> {
  const expectedGeneration = ++connectGeneration;
  closeActiveSocket("reconnecting");

  performFit(false);
  const initialCols = terminal?.cols && terminal.cols >= 10 ? terminal.cols : DEFAULT_TERMINAL_COLS;
  const initialRows = terminal?.rows && terminal.rows >= 2 ? terminal.rows : DEFAULT_TERMINAL_ROWS;
  lastSentSize = { cols: initialCols, rows: initialRows };

  machineState.value = createInitialTerminalSessionState({
    title: props.tab.title,
    cols: initialCols,
    rows: initialRows,
    shell: props.tab.shell,
  });
  syncStateToParent();

  let ticket: DesktopTerminalTicket;
  try {
    ticket = await props.issueTicket({ cols: initialCols, rows: initialRows });
  } catch (error) {
    if (expectedGeneration !== connectGeneration) return;
    const cancelled = isUserCancelledError(error);
    const message = cancelled
      ? operationMessage("sudoCancelledError")
      : formatTerminalError(error, operationMessage("ticketIssueFailed"));
    machineState.value = {
      ...machineState.value,
      status: "error",
      errorCode: cancelled ? "USER_CANCELLED" : "ticket_issue_failed",
      errorMessage: message,
    };
    syncStateToParent();
    if (!cancelled) {
      void feedback.notifyError(error, operationMessage("ticketIssueFailed"));
    }
    return;
  }

  if (expectedGeneration !== connectGeneration) return;

  let socket: WebSocket;
  try {
    socket = new WebSocket(ticket.wsUrl);
  } catch (error) {
    const message = formatTerminalError(error, operationMessage("wsInitFailed"));
    machineState.value = {
      ...machineState.value,
      status: "error",
      errorCode: "websocket_init_failed",
      errorMessage: message,
    };
    syncStateToParent();
    void feedback.notifyError(error, operationMessage("wsInitFailed"));
    return;
  }

  activeSocket = socket;

  socket.onopen = () => {
    if (expectedGeneration !== connectGeneration || activeSocket !== socket) return;
    stopPingTimer();
    pingTimer = window.setInterval(() => {
      if (activeSocket === socket && socket.readyState === WebSocket.OPEN) {
        socket.send(encodeClientFrame({ type: "ping", timestamp: Date.now() }));
      }
    }, TERMINAL_PING_INTERVAL_MS);
  };

  socket.onmessage = (event) => {
    if (expectedGeneration !== connectGeneration || activeSocket !== socket) return;
    if (typeof event.data !== "string") return;
    const frame = decodeServerFrame(event.data);
    if (!frame) return;

    machineState.value = reduceTerminalServerFrame(machineState.value, frame, Date.now());
    syncStateToParent();

    if (frame.type === "ready") {
      scheduleFit(true);
      if (props.active) {
        terminal?.focus();
      }
      if (props.tab.remoteHostId && props.tab.trustFingerprint) {
        emit("fingerprint-verified", props.tab.remoteHostId);
      }
      return;
    }

    if (frame.type === "output") {
      terminal?.write(frame.data);
      return;
    }

    if (frame.type === "exit") {
      stopPingTimer();
      const exitLabel =
        frame.exitCode !== null && frame.exitCode !== undefined ? String(frame.exitCode) : "0";
      const signalSuffix = frame.signal ? ` · ${frame.signal}` : "";
      terminal?.writeln(
        `\r\n[${operationMessage("sessionExitedTitle", exitLabel)}${signalSuffix}]`,
      );
      return;
    }

    if (frame.type === "error") {
      stopPingTimer();
      if (machineState.value.status === "untrusted-key") {
        emit("untrusted-host-key", {
          tabId: props.tab.id,
          remoteHostId: props.tab.remoteHostId,
          fingerprint: machineState.value.untrustedFingerprint,
          algorithm: machineState.value.untrustedKeyAlgorithm,
          mismatch: machineState.value.keyMismatch,
          message: frame.message,
        });
      } else {
        void feedback.tip.error(frame.message || operationMessage("sessionErrorTitle"));
      }
    }
  };

  socket.onclose = (event) => {
    if (expectedGeneration !== connectGeneration || activeSocket !== socket) return;
    stopPingTimer();
    activeSocket = undefined;

    if (machineState.value.status === "connecting" || machineState.value.status === "connected") {
      if (event.code === 1000) {
        machineState.value = {
          ...machineState.value,
          status: "exited",
          exitCode: machineState.value.exitCode ?? 0,
        };
      } else {
        const message = event.reason || operationMessage("wsClosedError");
        machineState.value = {
          ...machineState.value,
          status: "error",
          errorCode: `ws_closed_${event.code}`,
          errorMessage: message,
        };
        void feedback.tip.error(message);
      }
      syncStateToParent();
    }
  };
}

function triggerTofuModal(): void {
  emit("untrusted-host-key", {
    tabId: props.tab.id,
    remoteHostId: props.tab.remoteHostId,
    fingerprint: machineState.value.untrustedFingerprint,
    algorithm: machineState.value.untrustedKeyAlgorithm,
    mismatch: machineState.value.keyMismatch,
    message: machineState.value.errorMessage || operationMessage("tofuPendingError"),
  });
}

function clearTerminal(): void {
  terminal?.clear();
}

function getSelectedText(): string {
  return terminal?.getSelection() ?? "";
}

function pasteText(text: string): boolean {
  if (!text) return false;
  if (
    !activeSocket ||
    activeSocket.readyState !== WebSocket.OPEN ||
    !canSendTerminalInput(machineState.value.status)
  ) {
    return false;
  }
  activeSocket.send(encodeClientFrame({ type: "input", data: text }));
  terminal?.focus();
  return true;
}

defineExpose({
  clearTerminal,
  getSelectedText,
  pasteText,
});

watch(
  () => props.themeMode,
  (mode) => {
    if (terminal) {
      terminal.options.theme = getTerminalTheme(mode);
    }
  },
);

watch(
  () => props.fontSize,
  (size) => {
    if (terminal) {
      terminal.options.fontSize = size;
      scheduleFit(false);
    }
  },
);

watch(
  () => props.active,
  async (isActive) => {
    if (isActive) {
      await nextTick();
      if (!props.active || !terminal) return;
      performFit();
      terminal.refresh(0, terminal.rows - 1);
      terminal.focus();
    }
  },
);

watch(
  () => props.tab.reconnectNonce,
  () => {
    terminal?.reset();
    void connectSession();
  },
);

onMounted(() => {
  const container = viewportRef.value;
  if (!container) return;

  terminal = new Terminal({
    cursorBlink: true,
    cursorStyle: "block",
    fontFamily: TERMINAL_FONT_FAMILY,
    fontSize: props.fontSize,
    lineHeight: 1.24,
    scrollback: 5000,
    allowProposedApi: false,
    theme: getTerminalTheme(props.themeMode),
  });
  fitAddon = new FitAddon();
  terminal.loadAddon(fitAddon);
  terminal.open(container);

  dataDisposable = terminal.onData((data) => {
    if (
      activeSocket &&
      activeSocket.readyState === WebSocket.OPEN &&
      canSendTerminalInput(machineState.value.status)
    ) {
      activeSocket.send(encodeClientFrame({ type: "input", data }));
    }
  });

  resizeObserver = new ResizeObserver(() => {
    if (props.active) {
      scheduleFit(false);
    }
  });
  resizeObserver.observe(container);

  void connectSession();
});

onBeforeUnmount(() => {
  connectGeneration += 1;
  closeActiveSocket("tab_closed");
  if (fitRafId !== undefined) {
    window.cancelAnimationFrame(fitRafId);
    fitRafId = undefined;
  }
  resizeObserver?.disconnect();
  resizeObserver = undefined;
  dataDisposable?.dispose();
  dataDisposable = undefined;
  terminal?.dispose();
  terminal = undefined;
  fitAddon = undefined;
});
</script>

<template>
  <div
    :inert="!active"
    class="ht-terminal-pane"
    :data-status="machineState.status"
    :data-testid="`terminal-pane-${tab.id}`"
  >
    <div
      v-if="machineState.status === 'untrusted-key'"
      class="ht-session-card"
      data-testid="terminal-session-tofu-card"
    >
      <Fingerprint :size="16" />
      <div class="ht-session-card-text">
        <strong>
          {{
            machineState.keyMismatch
              ? operationMessage("tofuMismatchTitle")
              : operationMessage("tofuFirstTimeTitle")
          }}
        </strong>
        <span class="ht-mono ht-muted">
          {{ machineState.untrustedFingerprint || machineState.errorMessage }}
          <template v-if="machineState.untrustedKeyAlgorithm">
            ({{ machineState.untrustedKeyAlgorithm }})
          </template>
        </span>
      </div>
      <div class="ht-session-card-actions">
        <button type="button" class="button primary" @click="triggerTofuModal">
          {{ operationMessage("verifyAndTrustAction") }}
        </button>
        <button type="button" class="button" @click="emit('request-close', tab.id)">
          <X :size="14" />
          <span>{{ operationMessage("closeTabAction") }}</span>
        </button>
      </div>
    </div>

    <div
      v-else-if="machineState.status === 'error'"
      class="ht-session-card"
      data-testid="terminal-session-error-card"
    >
      <ShieldAlert :size="16" />
      <div class="ht-session-card-text">
        <strong>{{ operationMessage("sessionErrorTitle") }}</strong>
        <span class="ht-muted">
          {{ machineState.errorMessage || operationMessage("sessionErrorFallback") }}
        </span>
      </div>
      <div class="ht-session-card-actions">
        <button type="button" class="button primary" @click="emit('request-reconnect', tab.id)">
          <RotateCw :size="14" />
          <span>{{ operationMessage("reconnectAction") }}</span>
        </button>
        <button type="button" class="button" @click="emit('request-close', tab.id)">
          <span>{{ operationMessage("closeTabAction") }}</span>
        </button>
      </div>
    </div>

    <div
      v-else-if="machineState.status === 'exited'"
      class="ht-session-card"
      role="status"
      data-testid="terminal-session-exit-card"
    >
      <Unplug :size="16" />
      <div class="ht-session-card-text">
        <strong class="ht-num">
          {{ operationMessage("sessionExitedTitle", machineState.exitCode ?? 0) }}
        </strong>
        <span class="ht-muted">{{ operationMessage("sessionExitedHint") }}</span>
      </div>
      <div class="ht-session-card-actions">
        <button type="button" class="button primary" @click="emit('request-reconnect', tab.id)">
          <RotateCw :size="14" />
          <span>{{ operationMessage("reopenSessionAction") }}</span>
        </button>
        <button type="button" class="button" @click="emit('request-close', tab.id)">
          <span>{{ operationMessage("closeTabAction") }}</span>
        </button>
      </div>
    </div>

    <div ref="viewportRef" class="ht-xterm-host" />
  </div>
</template>
