<script setup lang="ts">
import { computed, ref, shallowRef, watch } from "vue";
import { Cable, ShieldCheck, TriangleAlert } from "lucide-vue-next";
import type { LadderState, LadderPolicy } from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { callJson } from "../api";
import { changes, draftPeers, t, type Peer, type VirtualInterface } from "../interfaces";
import type { Client, Choice } from "../definitions/types";
import type { EnginePolicy } from "../network";

const props = defineProps<{
  client: Client;
  state: LadderState;
  choices: Choice[];
  search: string;
  refresh: number;
  busy: boolean;
  manage: boolean;
  execute: (action: () => Promise<void>) => Promise<boolean>;
  save: (policy: LadderPolicy) => Promise<void>;
}>();
defineEmits<{ settings: [] }>();
const devices = shallowRef<VirtualInterface[]>();
const failed = ref(false);
const selected = ref("");
const mode = ref("protect");
const networks = ref<string[]>([]);
const address = ref("");
const port = ref<number | "">("");
const outbound = ref("DIRECT");
const preview = shallowRef<LadderPolicy>();
const active = computed(
  () =>
    props.state.policy.settings.tun &&
    ((props.state.policy as EnginePolicy).engine ?? "mihomo") === "mihomo",
);
const options = computed(() =>
  props.choices.filter(
    (c) => c.value !== "REJECT" && !props.state.nodes.some((n) => n.id === c.value && !n.available),
  ),
);
const label = (id: string) =>
  id === "DIRECT" ? t("direct") : (props.choices.find((c) => c.value === id)?.label ?? id);
const types: Record<string, string> = {
  wireguard: "WireGuard",
  tailscale: "Tailscale",
  tun: "TUN / TAP",
};
const visible = computed(
  () =>
    devices.value?.filter((d) =>
      [d.name, d.kind, ...d.networks]
        .join(" ")
        .toLowerCase()
        .includes(props.search.trim().toLowerCase()),
    ) ?? [],
);
const saved = computed(() => draftPeers(props.state.policy, selected.value));
const endpoints = computed(
  () => devices.value?.find((d) => d.name === selected.value)?.peers ?? [],
);
const daemon = computed(() =>
  props.state.policy.bindings.find((b) => b.path.split("/").at(-1) === "tailscaled"),
);
function peerLabel(peer: Peer) {
  return peer.outbound === "excluded"
    ? t("excluded")
    : peer.outbound
      ? label(peer.outbound)
      : t("unmatched");
}
function handshake(peer: Peer) {
  return peer.handshake
    ? t("last", {
        time: formatDesktopDateTime(new Date(peer.handshake * 1000).toISOString(), {
          includeZoneLabel: false,
        }),
      })
    : t("never");
}
const diff = computed(() =>
  preview.value ? changes(props.state.policy, preview.value, label) : [],
);
const removed = computed(() =>
  props.state.policy.settings.exclusions.some(
    (c) => !preview.value?.settings.exclusions.includes(c),
  ),
);
watch(
  [() => props.state.version, () => props.refresh],
  async (_, __, onCleanup) => {
    let cancelled = false;
    onCleanup(() => {
      cancelled = true;
    });
    selected.value = "";
    failed.value = false;
    devices.value = undefined;
    try {
      const result = await callJson<VirtualInterface[]>(props.client, "GET", "/interfaces");
      if (!cancelled) devices.value = result;
    } catch {
      if (!cancelled) failed.value = true;
    }
  },
  { immediate: true },
);

const version = computed(() => props.state.version);
const request = computed(() => ({
  version: version.value,
  name: selected.value,
  mode: mode.value,
  networks: networks.value.slice(),
  address: address.value.trim(),
  port: port.value || 0,
  outbound: outbound.value,
}));
watch(
  request,
  () => {
    preview.value = undefined;
  },
  { flush: "sync" },
);
function toggle(d: VirtualInterface) {
  selected.value = selected.value === d.name ? "" : d.name;
  mode.value = "protect";
  networks.value = d.missing.filter((c) => Number(c.split("/")[1]) >= (c.includes(":") ? 32 : 8));
  address.value = "";
  port.value = "";
  outbound.value = "DIRECT";
  if (d.kind === "wireguard") {
    if (endpoints.value.length === 1) choose(endpoints.value[0]!);
    else if (!endpoints.value.length && saved.value.length === 1) choose(saved.value[0]!);
  }
  if (
    d.kind === "tailscale" &&
    daemon.value &&
    options.value.some((c) => c.value === daemon.value?.outbound)
  ) {
    outbound.value = daemon.value.outbound;
  }
}
function choose(peer: Peer) {
  address.value = peer.address;
  port.value = peer.port;
  outbound.value = options.value.some((c) => c.value === peer.outbound) ? peer.outbound : "DIRECT";
}
function check() {
  void props.execute(async () => {
    const input = request.value;
    const next = await callJson<LadderPolicy>(props.client, "POST", "/interfaces/preview", input);
    if (request.value === input) preview.value = next;
  });
}
function confirmDraft() {
  const next = preview.value;
  if (next && diff.value.length && props.manage) void props.execute(() => props.save(next));
}
</script>

<template>
  <div class="interfaces">
    <div class="intro">
      {{ t("title") }}
      <button v-if="!active" type="button" class="text-action" @click="$emit('settings')">
        {{ t("inactive") }}
      </button>
    </div>
    <div v-if="!visible.length" class="intro">
      {{ t(failed ? "failed" : devices ? "empty" : "loading") }}
    </div>
    <article v-for="d in visible" :key="d.name" :class="{ expanded: selected === d.name }">
      <header>
        <Cable :size="19" />
        <div class="identity">
          <strong>{{ d.name }}</strong>
          <small>{{ types[d.kind] ?? d.kind }} · {{ t(d.up ? "up" : "down") }}</small>
        </div>
        <div class="coverage">
          <span v-if="d.defaultRoute || d.kind === 'tun'" class="risk"
            ><TriangleAlert :size="15" />{{
              t(d.defaultRoute ? "defaultRoute" : "anotherTun")
            }}</span
          >
          <span v-else-if="d.missing.length">{{ t("missing", { count: d.missing.length }) }}</span>
          <span v-else-if="d.networks.length"><ShieldCheck :size="15" />{{ t("covered") }}</span>
          <small v-else>{{ t("noRoutes") }}</small>
          <small v-if="d.networks.length"
            >{{ d.networks.slice(0, 2).join(" · ") }}{{ d.networks.length > 2 ? " …" : "" }}</small
          >
          <small v-if="d.peers.length === 1"
            >UDP · {{ peerLabel(d.peers[0]!) }} · {{ handshake(d.peers[0]!) }}</small
          >
          <small v-else-if="d.peers.some((p) => !p.handshake)">{{ t("never") }}</small>
          <small v-if="d.kind === 'tailscale' && daemon"
            >tailscaled → {{ label(daemon.outbound) }}</small
          >
        </div>
        <button
          type="button"
          class="button"
          :disabled="busy || (!d.networks.length && !['wireguard', 'tailscale'].includes(d.kind))"
          :aria-expanded="selected === d.name"
          @click="toggle(d)"
        >
          {{ t(selected === d.name ? "close" : "edit") }}
        </button>
      </header>
      <fieldset v-if="selected === d.name" :disabled="busy || !manage">
        <p v-if="d.kind === 'tailscale' || d.kind === 'wireguard'">
          {{ t(d.kind === "tailscale" ? "ts" : "wg") }}
        </p>
        <small v-if="d.networks.length">{{ t("networks") }}</small>
        <div v-if="d.networks.length" class="line ranges">
          <label v-for="net in d.networks" :key="net">
            <input v-if="d.missing.includes(net)" v-model="networks" type="checkbox" :value="net" />
            <ShieldCheck v-else :size="16" :aria-label="t('covered')" />
            {{ net }}
          </label>
        </div>
        <div v-if="d.kind === 'tailscale' || d.kind === 'wireguard'" class="line">
          <label><input v-model="mode" type="radio" value="protect" />{{ t("protect") }}</label>
          <label v-if="d.kind === 'wireguard'"
            ><input v-model="mode" type="radio" value="peer" />{{ t("peer") }}</label
          >
          <label v-else
            ><input v-model="mode" type="radio" value="tailscale" />{{ t("daemon") }}</label
          >
        </div>
        <div v-if="mode === 'peer' && saved.length" class="line">
          <small>{{ t("existing") }}</small>
          <button
            v-for="(p, i) in saved"
            :key="i"
            class="text-action"
            type="button"
            @click="choose(p)"
          >
            {{ p.address }} · {{ p.port }} → {{ label(p.outbound) }}
          </button>
        </div>
        <div v-if="mode === 'peer'" class="line">
          <small>{{ t(endpoints.length ? "current" : "none") }}</small>
          <button
            v-for="(p, i) in endpoints"
            :key="i"
            type="button"
            class="text-action"
            @click="choose(p)"
          >
            {{ p.address }} · {{ p.port }} · {{ peerLabel(p) }} · {{ handshake(p) }}
          </button>
        </div>
        <div v-if="mode !== 'protect'" class="line">
          <template v-if="mode === 'peer'">
            <label
              >{{ t("address") }}<input v-model="address" autocomplete="off" spellcheck="false"
            /></label>
            <label
              >{{ t("port") }}<input v-model.number="port" type="number" min="1" max="65535"
            /></label>
          </template>
          <label
            >{{ t("exit")
            }}<select v-model="outbound">
              <option v-for="o in options" :key="o.value" :value="o.value">
                {{ label(o.value) }}
              </option>
            </select></label
          >
        </div>
        <small v-if="mode !== 'protect' && outbound !== 'DIRECT'">{{ t("fallback") }}</small>
        <div v-if="preview" class="preview">
          <div v-for="(line, i) in diff" :key="i">{{ line }}</div>
          <small v-if="removed">{{ t("shared") }}</small>
          <small v-if="!diff.length">{{ t("noChange") }}</small>
        </div>
        <div class="line">
          <button
            v-if="!preview"
            type="button"
            class="button primary"
            :disabled="
              mode === 'protect' ? !networks.length : mode === 'peer' && (!address.trim() || !port)
            "
            @click="check"
          >
            {{ t("preview") }}
          </button>
          <button
            v-else-if="diff.length"
            type="button"
            class="button primary"
            @click="confirmDraft"
          >
            {{ t("save") }}
          </button>
        </div>
      </fieldset>
    </article>
  </div>
</template>

<style scoped>
.interfaces {
  flex: 1;
  min-height: 0;
  overflow: auto;
  font-size: 13px;
  overflow-wrap: anywhere;
}
.intro {
  padding: 10px 16px;
  color: var(--text-muted);
}
.intro button {
  white-space: normal;
  text-align: start;
  padding: 0;
}
article {
  border-top: 1px solid var(--border);
}
header {
  display: flex;
  align-items: center;
  gap: 14px;
  padding: 13px 16px;
}
header > svg,
.ranges svg,
.coverage svg {
  color: var(--accent-text);
}
.identity {
  width: clamp(95px, 20%, 175px);
}
.coverage {
  min-width: 0;
  flex: 1;
}
.coverage span,
.line,
label {
  display: flex;
  align-items: center;
  gap: 6px;
}
.coverage .risk svg {
  color: var(--warning);
}
.expanded {
  background: var(--surface-subtle);
}
fieldset {
  display: grid;
  min-width: 0;
  gap: 12px;
  border: 0;
  margin: 0;
  padding: 0 16px 16px 49px;
}
p {
  margin: 0;
}
.line {
  flex-wrap: wrap;
  gap: 10px 18px;
}
.line .text-action {
  white-space: normal;
  text-align: start;
  overflow-wrap: anywhere;
  max-width: 100%;
}
.ranges {
  max-height: 130px;
  overflow: auto;
}
input[type="number"] {
  width: 92px;
}
label {
  min-width: 0;
  max-width: 100%;
}
.preview {
  border-left: 3px solid var(--accent);
  padding: 8px 12px;
  background: var(--surface);
  line-height: 1.7;
}
@media (max-width: 880px) {
  header {
    gap: 8px;
    padding-inline: 10px;
  }
  header > svg {
    display: none;
  }
  fieldset {
    padding-inline: 10px;
  }
}
</style>
