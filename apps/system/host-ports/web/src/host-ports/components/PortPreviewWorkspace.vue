<script setup lang="ts">
import {
  CornerDownLeft,
  ExternalLink,
  GlobeLock,
  Laptop,
  Maximize2,
  RotateCw,
  ShieldCheck,
  Smartphone,
  Tablet,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, ref, watch } from "vue";
import { VIEWPORT_PRESET_OPTIONS } from "../definitions/constants";
import type {
  DesktopHostPortItem,
  PreviewSessionState,
  PreviewViewportPreset,
} from "../definitions/types";
import { resolveViewportFrameStyle } from "../helpers";

const props = defineProps<{
  open: boolean;
  canPreview: boolean;
  previewOrigin: string;
  session: PreviewSessionState | null;
  previewablePorts: readonly DesktopHostPortItem[];
  viewportPreset: PreviewViewportPreset;
  busy: boolean;
}>();

const emit = defineEmits<{
  close: [];
  "select-port": [port: number];
  "navigate-path": [port: number, path: string];
  "reload-preview": [];
  "open-new-tab": [port: number, path: string];
  "update:viewportPreset": [preset: PreviewViewportPreset];
}>();

const closeBtnRef = ref<HTMLButtonElement>();
let previousFocus: HTMLElement | null = null;

function onKeydown(event: KeyboardEvent): void {
  if (event.key === "Escape" && props.open && !event.defaultPrevented) {
    event.preventDefault();
    emit("close");
  }
}

watch(
  () => props.open,
  async (isOpen, wasOpen) => {
    if (isOpen && !wasOpen) {
      previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      window.addEventListener("keydown", onKeydown);
      await nextTick();
      closeBtnRef.value?.focus({ preventScroll: true });
    } else if (!isOpen && wasOpen) {
      window.removeEventListener("keydown", onKeydown);
      previousFocus?.focus({ preventScroll: true });
      previousFocus = null;
    }
  },
);

onBeforeUnmount(() => {
  window.removeEventListener("keydown", onKeydown);
});

const pathDraft = ref("/");

watch(
  () => props.session?.targetPath,
  (nextPath) => {
    pathDraft.value = nextPath ?? "/";
  },
  { immediate: true },
);

const portSelectOptions = computed(() => {
  const map = new Map<number, string>();
  for (const item of props.previewablePorts) {
    if (!map.has(item.port)) {
      const proc = item.processName ? ` (${item.processName})` : "";
      map.set(item.port, `:${item.port}${proc}`);
    }
  }
  if (props.session && !map.has(props.session.port)) {
    map.set(props.session.port, `:${props.session.port} (快速预览)`);
  }
  return [...map.entries()]
    .sort(([left], [right]) => left - right)
    .map(([port, label]) => ({ port, label }));
});

const effectiveGatewayOrigin = computed(
  () => props.session?.previewOrigin || props.previewOrigin || "http://127.0.0.1:8082",
);

const viewportFrameStyle = computed(() => resolveViewportFrameStyle(props.viewportPreset));

function onPortSelectChange(event: Event): void {
  const raw = (event.target as HTMLSelectElement).value;
  const port = Number(raw);
  if (Number.isSafeInteger(port) && port >= 1 && port <= 65_535) {
    emit("select-port", port);
  }
}

function submitSubPath(): void {
  if (!props.session) return;
  emit("navigate-path", props.session.port, pathDraft.value);
}

function handleOpenExternal(): void {
  if (!props.session) return;
  emit("open-new-tab", props.session.port, pathDraft.value);
}
</script>

<template>
  <Transition name="hp-drawer-fade">
    <div
      v-if="open"
      class="hp-drawer-backdrop"
      role="dialog"
      aria-modal="true"
      aria-labelledby="hp-preview-drawer-title"
      data-testid="port-preview-drawer"
      @click.self="emit('close')"
    >
      <aside
        class="hp-preview-drawer"
        aria-label=":8082 独立跨源本地 Web 预览抽屉"
        data-testid="port-preview-cabin"
      >
        <header class="hp-drawer-header">
          <div class="hp-drawer-heading">
            <GlobeLock :size="16" />
            <h2 id="hp-preview-drawer-title">本地 Web 预览</h2>
            <span v-if="session" class="hp-origin-chip hp-mono hp-num">
              127.0.0.1:{{ session.port }}
            </span>
            <span class="hp-isolation-badge" data-testid="three-origin-badge">
              <ShieldCheck :size="14" />
              <span>三源隔离 :8082</span>
            </span>
          </div>

          <div class="hp-drawer-actions">
            <button
              type="button"
              class="button"
              :disabled="!canPreview || !session || busy"
              aria-description="签发最新 :8082 引导票据并在独立浏览器新标签页打开"
              data-testid="preview-open-external"
              @click="handleOpenExternal"
            >
              <ExternalLink :size="14" />
              <span>新标签打开</span>
            </button>
            <button
              ref="closeBtnRef"
              type="button"
              class="button"
              aria-label="关闭本地 Web 预览抽屉"
              data-testid="preview-drawer-close"
              @click="emit('close')"
            >
              <X :size="14" />
              <span>关闭</span>
            </button>
          </div>
        </header>

        <div class="hp-devtools-bar">
          <div class="hp-devtools-address-group">
            <label class="hp-port-switcher-wrap">
              <span class="hp-sr-only">目标预览端口切换器</span>
              <select
                :value="session?.port ?? ''"
                class="hp-port-switcher hp-mono hp-num"
                aria-label="目标预览端口切换"
                :disabled="!canPreview || busy || portSelectOptions.length === 0"
                data-testid="preview-port-switcher"
                @change="onPortSelectChange"
              >
                <option v-if="!session" value="" disabled>选择端口…</option>
                <option v-for="opt in portSelectOptions" :key="opt.port" :value="opt.port">
                  {{ opt.label }}
                </option>
              </select>
            </label>

            <form class="hp-address-bar" @submit.prevent="submitSubPath">
              <span class="hp-origin-chip hp-mono">
                <GlobeLock :size="14" />
                <span>{{ effectiveGatewayOrigin }}</span>
                <strong v-if="session" class="hp-num">→ :{{ session.port }}</strong>
              </span>
              <input
                v-model="pathDraft"
                type="text"
                class="hp-path-input hp-mono"
                placeholder="/ (输入如 /docs 回车重新签发票据跳转)"
                aria-label="预览起始子路径"
                :disabled="!canPreview || !session || busy"
                data-testid="preview-subpath-input"
              />
              <button
                type="submit"
                class="hp-address-go"
                :disabled="!canPreview || !session || busy"
                aria-label="跳转子路径"
                data-testid="preview-subpath-go"
              >
                <CornerDownLeft :size="14" />
              </button>
            </form>

            <button
              type="button"
              class="button hp-icon-only-btn"
              :disabled="!canPreview || !session || busy"
              aria-label="刷新预览"
              data-testid="preview-reload-btn"
              @click="emit('reload-preview')"
            >
              <RotateCw :size="14" :class="{ 'hp-spin': busy }" />
            </button>
          </div>

          <div class="hp-devtools-tools">
            <div class="hp-seg-group" role="group" aria-label="响应式视口预设切换">
              <button
                v-for="vp in VIEWPORT_PRESET_OPTIONS"
                :key="vp.key"
                type="button"
                class="hp-seg-btn hp-num"
                :class="{ active: viewportPreset === vp.key }"
                :aria-pressed="viewportPreset === vp.key"
                :aria-description="vp.label"
                :data-testid="`viewport-preset-${vp.key}`"
                @click="emit('update:viewportPreset', vp.key)"
              >
                <Maximize2 v-if="vp.key === 'responsive'" :size="14" />
                <Laptop v-else-if="vp.key === 'desktop'" :size="14" />
                <Tablet v-else-if="vp.key === 'tablet'" :size="14" />
                <Smartphone v-else :size="14" />
                <span>{{ vp.label }}</span>
              </button>
            </div>
          </div>
        </div>

        <div class="hp-preview-stage">
          <div v-if="!canPreview" class="hp-preview-placeholder" role="status">
            <div class="hp-placeholder-icon">
              <GlobeLock :size="32" />
            </div>
            <h2>未授予本地端口跨源预览权限</h2>
            <p>
              当前账号缺少
              <code class="hp-mono">host.ports/preview</code> 权限，仅可巡检宿主机端口监听状态。
            </p>
          </div>

          <div
            v-else-if="session"
            class="hp-viewport-canvas"
            :data-preset="viewportPreset"
            data-testid="preview-viewport-canvas"
          >
            <div class="hp-viewport-frame" :style="viewportFrameStyle">
              <iframe
                :key="session.issuedAtMs"
                :src="session.bootstrapUrl"
                class="hp-preview-iframe"
                aria-label="MistyBerry :8082 跨源本地 Web 开发服务预览"
                data-testid="preview-iframe"
              />
            </div>
          </div>

          <div v-else class="hp-preview-placeholder" role="status">
            <div class="hp-placeholder-icon">
              <GlobeLock :size="32" />
            </div>
            <h2>选择或输入本地端口开启 :8082 安全预览</h2>
            <p>
              预览流量经
              <code class="hp-mono">{{ effectiveGatewayOrigin }}</code> 独立跨源网关转发至本机
              <code class="hp-mono">127.0.0.1:&lt;port&gt;</code>，由短期一次性 AES-256-GCM
              票据兑换独立 <code class="hp-mono">HttpOnly</code> 会话，严密隔离
              <code class="hp-mono">:8080</code> 主源管理凭据。
            </p>

            <div v-if="portSelectOptions.length > 0" class="hp-quick-port-picks">
              <span class="hp-picks-label">检测到可预览 TCP 端口：</span>
              <button
                v-for="opt in portSelectOptions.slice(0, 8)"
                :key="opt.port"
                type="button"
                class="button hp-mono hp-num"
                :disabled="busy"
                @click="emit('select-port', opt.port)"
              >
                {{ opt.label }}
              </button>
            </div>
          </div>
        </div>
      </aside>
    </div>
  </Transition>
</template>
