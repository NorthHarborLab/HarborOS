<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import { RefreshCw, Trash2 } from "lucide-vue-next";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import { callJson } from "../api";
import type { Client } from "../definitions/types";
import { dnsRows, dnsText as t, type DnsSnapshot, type DnsKey, type DnsAnswer } from "../dnsCache";

const props = defineProps<{
  client: Client;
  native: boolean;
  manage: boolean;
  network: boolean;
  running: boolean;
  busy: boolean;
  execute: (f: () => Promise<void>) => Promise<boolean>;
  elevated: <T>(action: () => Promise<T>) => Promise<T>;
}>();
const appFeedback = useAppFeedback(props.client);
const host = ref("");
const type = ref<DnsKey["type"]>("A");
const query = ref("");
const confirming = ref(false);
const failed = ref(false);
const answer = shallowRef<DnsAnswer>();
const snapshot = shallowRef<DnsSnapshot>();
const seconds = ref(0);
const available = computed(() => props.running && !!snapshot.value?.available);
const rows = computed(() => dnsRows(snapshot.value?.items ?? [], query.value, seconds.value));
const [Grid, grid] = useVbenVxeGrid<(typeof rows.value)[number]>({
  persistenceKey: props.native ? "ladder-dns-native" : "ladder-dns-local",
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    height: "100%",
    cellConfig: { height: 42 },
    showOverflow: "ellipsis",
    rowConfig: { keyField: "id" },
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    columns: [
      { field: "host", title: t("domain"), minWidth: 155 },
      { field: "type", title: t("type"), width: 70 },
      { field: "address", title: t("address"), minWidth: 158 },
      { field: "ttl", title: t("ttl"), width: 128 },
      { field: "hits", title: t("count"), width: 72 },
      {
        field: "actions",
        title: t("action"),
        width: 76,
        visible: props.manage && !props.native,
        slots: { default: "actions" },
      },
    ],
    proxyConfig: {
      response: { list: "result" },
      ajax: { query: async () => ({ result: rows.value, page: { total: rows.value.length } }) },
    },
  },
});
watch(
  rows,
  () => {
    if (grid.isMounted) void grid.query({}, { silent: true });
  },
  { flush: "post" },
);
watch([host, type], () => {
  answer.value = undefined;
});
let epoch = 0;
let timer: number | undefined;
let checked = performance.now();
let pending = false;
async function load() {
  const current = ++epoch;
  pending = true;
  try {
    const data = await callJson<DnsSnapshot>(
      props.client,
      "GET",
      "/dns/cache" + (props.native ? "?native=1" : ""),
    );
    if (current !== epoch) return;
    snapshot.value = data;
    checked = performance.now();
    seconds.value = 0;
    failed.value = false;
  } catch {
    if (current === epoch) failed.value = true;
  } finally {
    if (current === epoch) pending = false;
  }
}
onMounted(() => {
  void grid.query();
  void load();
  timer = window.setInterval(() => {
    if (document.hidden) return;
    seconds.value = (performance.now() - checked) / 1000;
    if (!pending && !props.busy && seconds.value >= (props.native ? 3 : 10)) void load();
  }, 1000);
});
onBeforeUnmount(() => {
  epoch++;
  window.clearInterval(timer);
});
watch(
  () => props.running,
  () => {
    answer.value = undefined;
    snapshot.value = undefined;
    void load();
  },
);
function lookup() {
  const key = { host: host.value, type: type.value };
  void props.execute(async () => {
    answer.value = undefined;
    answer.value = await callJson<DnsAnswer>(props.client, "POST", "/dns/cache/query", key);
    query.value = "";
    await load();
  });
}
function remove(row: DnsKey) {
  void props.execute(async () => {
    await callJson(props.client, "POST", "/dns/cache/remove", { host: row.host, type: row.type });
    answer.value = undefined;
    await appFeedback.tip.success(t("removed"));
    await load();
  });
}
function clear() {
  confirming.value = false;
  void props.execute(async () => {
    if (props.native)
      await props.elevated(() => callJson(props.client, "POST", "/dns/cache/flush"));
    else await callJson(props.client, "POST", "/dns/cache/clear");
    answer.value = undefined;
    snapshot.value = undefined;
    await appFeedback.tip.success(t(props.native ? "flushed" : "cleared"));
    await load();
  });
}
</script>

<template>
  <section class="cache">
    <div class="row subbar controls">
      <input v-model="query" :placeholder="t('find')" :aria-label="t('find')" type="search" />
      <small v-if="failed">{{ t("failed") }}</small>
      <small v-else-if="native && available">{{
        t(snapshot?.connected ? "connected" : "waiting")
      }}</small>
      <button
        class="button"
        :aria-label="t('refresh')"
        :title="t('refresh')"
        :disabled="busy"
        @click="load"
      >
        <RefreshCw :size="14" />
      </button>
      <button
        v-if="native ? network : manage"
        class="button"
        :disabled="busy || (native ? !available : !snapshot?.items.length)"
        @click="confirming = true"
      >
        <Trash2 :size="14" />{{ t(native ? "flush" : "clear") }}
      </button>
    </div>
    <div class="grid-wrap">
      <Grid>
        <template #actions="{ row }">
          <button class="text-action" :disabled="busy" @click="remove(row)">
            {{ t("remove") }}
          </button>
        </template>
      </Grid>
    </div>
    <div class="dns-check">
      <form v-if="!native && network" class="row" @submit.prevent="lookup">
        <input
          v-model.trim="host"
          :aria-label="t('domain')"
          placeholder="example.org"
          maxlength="253"
          :disabled="busy"
          autocomplete="off"
        />
        <select v-model="type" :aria-label="t('type')" :disabled="busy">
          <option>A</option>
          <option>AAAA</option>
        </select>
        <button type="submit" class="button primary" :disabled="busy || !host || !available">
          {{ t("query") }}
        </button>
      </form>
      <strong v-if="answer" role="status">{{
        answer.addresses.length
          ? t(answer.cached ? "hit" : "fetched") + " · " + answer.addresses.join(", ")
          : t("empty")
      }}</strong>
      <small v-if="!available && !failed">{{ t("unavailable") }}</small>
      <small>{{ t(native ? "nativeHint" : "hint") }}</small>
    </div>
    <FormModal
      v-if="confirming"
      open
      :title="t(native ? 'flush' : 'clear')"
      :maximizable="false"
      :show-reset="false"
      :confirm-text="t(native ? 'flush' : 'clear')"
      @cancel="confirming = false"
      @confirm="clear"
    >
      {{ t(native ? "confirmNative" : "confirmLocal") }}
    </FormModal>
  </section>
</template>

<style scoped>
.cache {
  display: flex;
  flex-direction: column;
  min-height: 0;
  flex: 1;
}
.controls {
  flex-wrap: wrap;
}
.controls input {
  flex: 1 1 130px;
}
.cache .dns-check {
  max-height: 42%;
  overflow: auto;
}
</style>
