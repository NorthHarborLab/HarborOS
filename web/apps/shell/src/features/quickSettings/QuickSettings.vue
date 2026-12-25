<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from "vue";
import {
  LockKeyhole,
  RefreshCw,
  Volume,
  Volume1,
  Volume2,
  VolumeX,
  Wifi,
  WifiLow,
  WifiHigh,
  WifiOff,
  X,
} from "lucide-vue-next";
import MotionTransition from "@desktop/ui/MotionTransition.vue";
import FormModal from "@desktop/ui/FormModal.vue";
import { useAuthStore } from "../auth/store";
import { useSudoStore } from "../sudo/store";
import {
  useDevice,
  type AudioState,
  type Network,
  type WifiState,
  type WifiChange,
} from "./devices";

const open = defineModel<boolean>({ required: true });
const auth = useAuthStore();
const sudo = useSudoStore();
const trigger = ref<HTMLButtonElement>();
const panel = ref<HTMLElement>();
const audio = useDevice<AudioState, { volume: number } | { muted: boolean }>(
  "/api/host/desktop/audio",
);
const wifi = useDevice<WifiState, WifiChange>("/api/host/desktop/wifi");
const { state: sound, busy: adjusting, error: audioError } = audio;
const { state: wireless, busy: scanning, error: wifiError } = wifi;
const readAudio = computed(() => auth.can("host.audio/read"));
const readWifi = computed(() => auth.can("host.wifi/read"));
const wifiMissing = computed(() => wifi.errorCode.value === "wifi_missing");
const showWifi = computed(
  () => readWifi.value && !wifiMissing.value && !!(wireless.value || wifi.errorCode.value),
);
const canAdjust = computed(() => auth.can("host.audio/manage"));
const canConnect = computed(() => auth.can("host.wifi/manage"));
const connected = computed(() => wireless.value?.networks.find((item) => item.connected));
const networks = computed(
  () =>
    wireless.value?.networks
      .slice()
      .sort((a, b) => Number(b.connected) - Number(a.connected) || b.signal - a.signal) ?? [],
);
const volume = ref(0);
const soundIcon = computed(() => {
  if (!sound.value) return Volume;
  if (sound.value.muted) return VolumeX;
  if (volume.value === 0) return Volume;
  return volume.value < 50 ? Volume1 : Volume2;
});

const wifiSummary = computed(() => {
  if (!wireless.value) return wifiError.value ? "Wi-Fi 不可用" : "Wi-Fi";
  if (!wireless.value.enabled) return "Wi-Fi 已关闭";
  if (connected.value) return connected.value.ssid || "已连接隐藏网络";
  return "Wi-Fi 未连接";
});
const summary = computed(() =>
  [
    showWifi.value && wifiSummary.value,
    readAudio.value &&
      (sound.value ? (sound.value.muted ? "已静音" : "音量 " + sound.value.volume + "%") : "声音"),
  ]
    .filter(Boolean)
    .join(" · "),
);
const selected = ref<Network>();
const radioChange = ref<"enable" | "disable">();
const confirming = computed(() => !!radioChange.value || !!selected.value);
const password = ref("");
const elevating = ref(false);
const operation = computed(() => {
  if (radioChange.value) return radioChange.value === "enable" ? "开启" : "关闭";
  return selected.value?.connected ? "断开连接" : "连接";
});
const needsPassword = computed(
  () => !!selected.value && !selected.value.connected && !!selected.value.security,
);
function refresh(scan = false) {
  if (readAudio.value) void audio.update();
  if (readWifi.value) void refreshWifi(scan);
}
async function refreshWifi(scan: boolean) {
  if (scanning.value) return;
  if (await wifi.update(undefined, scan ? "?scan=true" : "")) return;
  // 主动扫描失败时仍可读取无线电状态，保留关闭入口。
  if (scan && !wifiMissing.value && !wifi.signal.aborted) {
    const scanError = wifiError.value;
    if (await wifi.update()) wifiError.value = scanError;
  }
}
onMounted(() => refresh());
watch(wifiMissing, (missing) => {
  if (!missing) return;
  wireless.value = undefined;
  clearSelection();
  if (!readAudio.value) open.value = false;
});
watch(sound, (value) => {
  volume.value = value?.volume ?? 0;
});
watch(open, async (visible) => {
  if (!visible) {
    clearSelection();
    return;
  }
  refresh(true);
  await nextTick();
  panel.value?.focus({ preventScroll: true });
});
function close() {
  open.value = false;
  trigger.value?.focus({ preventScroll: true });
}
function clearSelection() {
  selected.value = undefined;
  radioChange.value = undefined;
  password.value = "";
}
async function changeVolume() {
  if (!canAdjust.value || !sound.value) return;
  if (!(await audio.update({ volume: volume.value }))) volume.value = sound.value?.volume ?? 0;
}
async function authorize(target: Network | "enable" | "disable") {
  if (elevating.value || scanning.value || !canConnect.value) return;
  elevating.value = true;
  wifiError.value = "";
  try {
    await sudo.requestElevation({
      appName: "主机 Wi-Fi",
      reason: "更改无线网络可能中断远程桌面连接",
      signal: wifi.signal,
    });
    if (!open.value || wifi.signal.aborted || !canConnect.value) return;
    if (typeof target === "string") radioChange.value = target;
    else selected.value = target;
  } catch (cause) {
    if (cause instanceof Error && !("code" in cause && cause.code === "USER_CANCELLED"))
      wifiError.value = cause.message;
  } finally {
    elevating.value = false;
  }
}
async function confirmNetwork() {
  const network = selected.value;
  if (!canConnect.value || scanning.value) return;
  if (radioChange.value) {
    if (await wifi.update({ operation: radioChange.value })) clearSelection();
    return;
  }
  if (!network) return;
  const change: WifiChange = {
    device: network.device,
    bssid: network.bssid,
    operation: network.connected ? "disconnect" : "connect",
    ...(needsPassword.value && password.value ? { password: password.value } : {}),
  };
  password.value = "";
  if (await wifi.update(change)) clearSelection();
}
</script>
<template>
  <button
    v-if="readAudio || showWifi"
    ref="trigger"
    class="quick-trigger"
    :aria-label="`主机快捷设置，${summary}`"
    aria-haspopup="dialog"
    aria-controls="quick-settings"
    :aria-expanded="open"
    @click="open = !open"
    @keydown.esc.stop.prevent="close"
  >
    <component
      v-if="showWifi"
      :is="wireless?.enabled ? Wifi : WifiOff"
      :class="{ searching: wireless?.enabled && !connected }"
      :size="16"
    />
    <component v-if="readAudio" :is="soundIcon" :size="16" />
  </button>
  <Teleport to="body">
    <div v-if="open" class="clock-dismiss" aria-hidden="true" @pointerdown="close" />
    <MotionTransition preset="panel">
      <section
        v-if="open"
        ref="panel"
        id="quick-settings"
        role="dialog"
        tabindex="-1"
        aria-label="主机快捷设置"
        @keydown.esc.stop.prevent="close"
      >
        <header>
          <div class="heading">
            <strong>{{ showWifi ? "Wi-Fi" : "声音" }}</strong>
            <template v-if="showWifi">
              <span v-if="scanning" role="status">正在刷新…</span>
              <span v-else-if="wireless?.enabled && !connected">未连接</span>
            </template>
          </div>
          <label v-if="showWifi && wireless" class="radio-control">
            <span class="switch-track" :class="{ enabled: wireless.enabled }">
              <input
                type="checkbox"
                role="switch"
                aria-label="Wi-Fi"
                :checked="wireless.enabled"
                :disabled="!canConnect || scanning || elevating"
                @click.prevent="authorize(wireless.enabled ? 'disable' : 'enable')"
              />
            </span>
            <span>{{ wireless.enabled ? "已开启" : "已关闭" }}</span>
          </label>
          <button
            class="icon-button"
            aria-label="刷新设备状态"
            :disabled="adjusting || scanning || elevating"
            @click="refresh(true)"
          >
            <RefreshCw :size="16" />
          </button>
          <button class="icon-button" aria-label="关闭快捷设置" @click="close">
            <X :size="16" />
          </button>
        </header>
        <div v-if="showWifi && (wifiError || wireless?.enabled)" class="wireless">
          <p v-if="wifiError && !confirming" role="alert">{{ wifiError }}</p>
          <p v-else-if="!networks.length">
            {{ scanning ? "正在查找附近的网络…" : "未找到附近的网络" }}
          </p>
          <ul v-if="networks.length">
            <li
              v-for="network in networks"
              :key="network.device + network.bssid"
              :class="{ connected: network.connected }"
            >
              <component
                :is="network.signal < 35 ? WifiLow : network.signal < 70 ? WifiHigh : Wifi"
                :size="19"
                :aria-label="'信号 ' + network.signal + '%'"
              />
              <div class="identity">
                <bdi>{{ network.ssid || "隐藏网络" }}</bdi>
                <small
                  ><LockKeyhole v-if="network.security" :size="14" />{{
                    network.connected ? "已连接" : network.security || "开放"
                  }}
                  · {{ network.signal }}%</small
                >
              </div>
              <button
                v-if="canConnect && (network.connected || network.ssid)"
                :disabled="scanning || elevating"
                class="network-action"
                @click="authorize(network)"
              >
                {{ network.connected ? "断开连接" : "连接" }}
              </button>
            </li>
          </ul>
        </div>
        <div v-if="readAudio" class="sound">
          <span v-if="adjusting && !sound">正在读取声音…</span>
          <div v-if="sound" class="row">
            <button
              class="icon-button"
              :aria-label="sound.muted ? '取消静音' : '静音'"
              :aria-pressed="sound.muted"
              :disabled="adjusting || !canAdjust"
              @click="audio.update({ muted: !sound.muted })"
            >
              <component :is="soundIcon" :size="16" />
            </button>
            <input
              v-model.number="volume"
              type="range"
              min="0"
              max="100"
              aria-label="主机音量"
              :disabled="adjusting || !canAdjust"
              :style="{ '--level': volume + '%' }"
              @change="changeVolume"
            />
            <output>{{ sound.muted ? "已静音 · " : "" }}{{ volume }}%</output>
          </div>
          <p v-if="audioError" role="alert">{{ audioError }}</p>
        </div>
      </section>
    </MotionTransition>
    <FormModal
      :open="confirming"
      :title="operation + ' Wi-Fi'"
      :confirm-text="radioChange === 'disable' ? '关闭 Wi-Fi' : operation"
      :initial-focus="needsPassword ? 'field' : 'cancel'"
      :busy="scanning && confirming"
      :maximizable="false"
      :show-reset="needsPassword"
      :confirm-disabled="!canConnect"
      @reset="password = ''"
      @cancel="clearSelection"
      @close="panel?.focus({ preventScroll: true })"
      @confirm="confirmNetwork"
    >
      <strong v-if="selected" class="target"
        ><bdi>{{ selected?.ssid || "隐藏网络" }}</bdi> · {{ selected?.device }}</strong
      >
      <p v-if="radioChange === 'disable'">
        关闭后，主机将断开所有 Wi-Fi 连接，直到重新开启 Wi-Fi。
      </p>
      <p v-else-if="radioChange === 'enable'">开启后，主机可能自动连接已保存的无线网络。</p>
      <p>更改主机网络可能中断当前远程桌面连接。</p>
      <label v-if="needsPassword" class="field"
        >Wi-Fi 密码<input
          v-model="password"
          type="password"
          maxlength="64"
          autocomplete="new-password"
          placeholder="已保存密码可留空"
          :disabled="scanning"
      /></label>
      <p v-if="wifiError" role="alert">{{ wifiError }}</p>
    </FormModal>
  </Teleport>
</template>
<style scoped>
.quick-trigger,
header,
.heading,
.row,
li,
small {
  display: flex;
  align-items: center;
  gap: 10px;
}
.quick-trigger {
  display: inline-flex;
  justify-content: center;
  padding: 0 10px;
  line-height: 1;
  height: 36px;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: var(--text);
  cursor: pointer;
}
.quick-trigger:hover,
.quick-trigger[aria-expanded="true"] {
  background: var(--control-hover);
}
.quick-trigger .searching {
  color: var(--text-muted);
}
.quick-trigger:active {
  background: var(--control-active);
}
#quick-settings {
  position: fixed;
  right: 12px;
  bottom: calc(var(--taskbar-height, 40px) + 10px);
  z-index: 10015;
  width: min(360px, calc(100vw - 24px));
  max-height: calc(100dvh - var(--taskbar-height, 40px) - 24px);
  display: flex;
  flex-direction: column;
  overflow: auto;
  outline: none;
  border: 1px solid var(--border-strong);
  border-radius: 12px;
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
  box-shadow: var(--shadow-elevated);
  color: var(--text);
  font: 14px/20px var(--font-sans);
  font-variant-numeric: tabular-nums;
}
header {
  padding: 12px 12px 12px 20px;
  gap: 4px;
}
.heading {
  flex: 1;
  min-width: 0;
  gap: 8px;
  flex-wrap: wrap;
}
.heading strong {
  font-size: 16px;
  font-weight: 600;
  color: var(--text-strong);
}
.radio-control {
  display: inline-flex;
  align-items: center;
  flex: none;
  white-space: nowrap;
  gap: 8px;
  margin-right: 8px;
  min-height: 32px;
  cursor: pointer;
}
.switch-track {
  display: flex;
  align-items: center;
  flex: none;
  width: 38px;
  height: 22px;
  box-sizing: border-box;
  padding: 2px;
  background: var(--text-muted);
  border-radius: 4px;
}
.switch-track.enabled {
  background: var(--accent);
}
.switch-track input {
  appearance: none;
  flex: none;
  width: 18px;
  height: 18px;
  margin: 0;
  padding: 0;
  border: none;
  border-radius: 3px;
  background: var(--surface-elevated);
  cursor: inherit;
}
.switch-track input:checked {
  transform: translateX(16px);
  background: var(--on-accent);
}
.radio-control:has(:disabled) {
  cursor: default;
  opacity: 0.65;
}
.radio-control:hover .enabled:has(:enabled) {
  background: var(--accent-hover);
}
.switch-track:focus-within {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
@media (forced-colors: active) {
  .switch-track {
    border: 1px solid ButtonText;
  }
  .switch-track input {
    background: ButtonText;
  }
  .switch-track input:checked {
    background: Highlight;
  }
}
.wireless {
  min-height: 0;
  overflow-y: auto;
  max-height: 280px;
  padding: 0 10px 10px;
}
.wireless p {
  margin: 4px 10px 8px;
}
.sound {
  border-top: 1px solid var(--border);
  padding: 14px;
  background: color-mix(in srgb, var(--surface-muted) 70%, transparent);
}
ul {
  padding: 0;
  margin: 0;
}
li {
  position: relative;
  padding: 10px 8px 10px 14px;
  gap: 14px;
  border-radius: 8px;
}
li.connected {
  background: var(--accent-soft);
}
li.connected::before {
  content: "";
  position: absolute;
  left: 0;
  width: 3px;
  height: 24px;
  border-radius: 2px;
  background: var(--accent);
}
.connected > svg,
.connected small {
  color: var(--accent-text);
}
.network-action {
  color: var(--accent-text);
  border: 0;
  background: transparent;
  font: inherit;
  padding: 6px 10px;
  border-radius: 6px;
  cursor: pointer;
}
.network-action:enabled:hover {
  background: var(--control-hover);
}
.network-action:enabled:active {
  background: var(--control-active);
}
.network-action:disabled {
  color: var(--text-muted);
  cursor: default;
}
.network-action:focus-visible,
input[type="range"]:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
.identity {
  flex: 1;
  min-width: 0;
}
.identity bdi {
  display: block;
  overflow: hidden;
  white-space: pre;
  text-overflow: ellipsis;
}
small,
span,
p {
  color: var(--text-muted);
  font-size: 12px;
}
small {
  gap: 4px;
}
p {
  margin: 8px 0 0;
  overflow-wrap: anywhere;
}
[role="alert"] {
  color: var(--danger);
}
.target {
  overflow-wrap: anywhere;
  white-space: pre-wrap;
}
.field {
  display: grid;
  gap: 6px;
  margin-top: 14px;
}
input[type="range"] {
  min-width: 0;
  flex: 1;
  appearance: none;
  height: 28px;
  border: none;
  padding: 0;
  background: linear-gradient(
      to right,
      var(--accent) var(--level),
      var(--border-strong) var(--level)
    )
    center / 100% 4px no-repeat;
  margin: 0;
  cursor: pointer;
}
input[type="range"]::-webkit-slider-thumb {
  appearance: none;
  width: 18px;
  height: 18px;
  border-radius: 50%;
  border: 3px solid var(--surface-elevated);
  background: var(--accent);
  box-shadow:
    0 0 0 1px var(--border-strong),
    0 1px 3px rgb(0 0 0 / 18%);
}
input[type="range"]::-moz-range-thumb {
  width: 12px;
  height: 12px;
  border-radius: 50%;
  border: 3px solid var(--surface-elevated);
  background: var(--accent);
}
input:disabled {
  opacity: 0.55;
  cursor: default;
}
@media (forced-colors: active) {
  input[type="range"],
  input[type="range"]::-webkit-slider-thumb {
    appearance: auto;
  }
}
output {
  text-align: right;
  min-width: 4ch;
  white-space: nowrap;
  font-size: 13px;
}
</style>
