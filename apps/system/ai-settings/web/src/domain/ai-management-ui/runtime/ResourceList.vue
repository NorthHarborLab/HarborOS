<script setup lang="ts">
import { computed, ref, watch } from "vue";
import EmptyState from "@mistyberry/desktop-sdk/ui/EmptyState.vue";
import SearchBox from "@mistyberry/desktop-sdk/ui/SearchBox.vue";
import { ArrowRight, BookOpen, Plug, Plus, RefreshCw } from "lucide-vue-next";
import { t } from "./labels";
import { names, targets, type Kind, type Manager, type Snapshot, type Target } from "./profile";

const props = defineProps<{
  kind: Kind;
  manager: Manager;
  snapshot?: Snapshot;
  editable: boolean;
  busy: boolean;
}>();
const emit = defineEmits<{
  engine: [target: Target];
  edit: [index: number];
  remove: [index: number];
  sync: [];
}>();
const native = ref(false);
const query = ref("");
const platform = ref<Target>("codex");
const loading = ref(false);
const entries = ref<{ name: string; info: string; detail: string }[]>([]);
const error = ref("");
let sequence = 0;
const label = computed(() => (props.kind === "skills" ? "addSkill" : "addServer"));
const managedOnly = computed(
  () => props.kind === "mcp" && !["agy", "codex"].includes(platform.value),
);
const managed = computed(() => props.snapshot?.profile[props.kind] ?? []);
function matches(...values: string[]) {
  return values.join(" ").toLowerCase().includes(query.value.trim().toLowerCase());
}
const rows = computed(() =>
  managed.value
    .map((entry, index) => ({
      entry,
      index,
      summary: "body" in entry ? entry.description : entry.url || entry.command || "",
    }))
    .filter(({ entry, summary }) => matches(entry.name, summary, ...entry.targets)),
);
const discovered = computed(() =>
  entries.value.filter((row) => matches(row.name, row.detail, row.info)),
);

async function discover(refresh = false) {
  const id = platform.value;
  const generation = ++sequence;
  entries.value = [];
  loading.value = true;
  error.value = "";
  try {
    if (managedOnly.value) return;
    const api = props.manager.client.aiAdmin;
    if (props.kind === "skills") {
      const catalog = await api.discoverCliEngine(id, { refresh });
      if (generation === sequence) {
        entries.value = catalog.commands.map((item) => ({
          name: item.name,
          detail: item.description,
          info: item.scope,
        }));
        if (catalog.loginRequired) error.value = t("signIn");
      }
    } else {
      const catalog = await api.cliExtensions(id, "mcp");
      if (generation === sequence)
        entries.value = catalog.items.map((item) => ({
          name: item.name,
          detail: item.transport,
          info: t(item.enabled ? "enabled" : "disabled"),
        }));
    }
  } catch {
    if (generation === sequence) error.value = t("unavailable");
  } finally {
    if (generation === sequence) loading.value = false;
  }
}
watch([native, platform, () => props.kind], () => {
  if (native.value) void discover();
});
</script>

<template>
  <section class="runtime-group">
    <div class="runtime-line runtime-toolbar">
      <div class="runtime-tabs">
        <button type="button" :aria-pressed="!native" @click="native = false">
          {{ t("managed") }} ({{ managed.length }})
        </button>
        <button type="button" :aria-pressed="native" @click="native = true">
          {{ t("discovered") }}
        </button>
      </div>
      <SearchBox v-model="query" compact :placeholder="t('search')" :aria-label="t('search')" />
      <button
        v-if="!native"
        type="button"
        class="button primary"
        :disabled="!editable || busy"
        @click="emit('edit', -1)"
      >
        <Plus :size="15" />{{ t(label) }}
      </button>
    </div>
    <template v-if="native">
      <div class="runtime-line">
        <h3>{{ t(kind === "skills" ? "nativeCommands" : "nativeServices") }}</h3>
        <select v-model="platform" :aria-label="t('platforms')">
          <option v-for="id in targets" :key="id" :value="id">{{ names[id] }}</option>
        </select>
        <button
          v-if="!managedOnly"
          type="button"
          class="button"
          :disabled="loading"
          @click="discover(true)"
        >
          <RefreshCw :size="14" />{{ t("refreshLive") }}
        </button>
      </div>
      <p v-if="managedOnly" class="muted">
        {{ t("managedMcpOnly") }}
        <button type="button" class="table-row-action" @click="emit('sync')">
          {{ t("sync") }} →
        </button>
      </p>
      <p v-else class="muted">{{ t("discoveryNote") }}</p>
      <p v-if="error" class="runtime-error" role="alert">{{ error }}</p>
      <p v-if="loading" role="status">{{ t("busy") }}</p>
      <template v-else>
        <div v-for="(row, index) in discovered" :key="index" class="runtime-card runtime-line">
          <div class="runtime-grow">
            <strong>{{ row.name }}</strong>
            <p class="muted">{{ row.detail }}</p>
          </div>
          <span class="protocol-badge">{{ row.info }}</span>
        </div>
        <EmptyState
          v-if="!managedOnly && !error && !discovered.length"
          compact
          icon="lucide:search"
          :title="t(query ? 'noMatches' : 'noDiscovery')"
        />
      </template>
      <div>
        <button type="button" class="button" @click="emit('engine', platform)">
          {{ t("configure") }}<ArrowRight :size="14" />
        </button>
      </div>
    </template>
    <template v-else-if="snapshot">
      <div class="runtime-line">
        <p class="muted runtime-grow">{{ t("saveHint") }}</p>
        <button type="button" class="table-row-action" @click="emit('sync')">
          {{ t("sync") }} →
        </button>
      </div>
      <div
        v-for="{ entry, index, summary } in rows"
        :key="entry.name"
        class="runtime-card runtime-line"
      >
        <span class="runtime-symbol"
          ><component :is="kind === 'skills' ? BookOpen : Plug" :size="17"
        /></span>
        <div class="runtime-grow">
          <div class="runtime-title">
            <strong>{{ entry.name }}</strong>
            <span v-for="id in entry.targets" :key="id" class="protocol-badge">{{
              names[id]
            }}</span>
          </div>
          <p class="muted">{{ summary }}</p>
          <code v-if="'bearerTokenEnv' in entry && entry.bearerTokenEnv">{{
            entry.bearerTokenEnv
          }}</code>
        </div>
        <div v-if="editable" class="table-row-actions">
          <button
            type="button"
            class="table-row-action"
            :disabled="busy"
            @click="emit('edit', index)"
          >
            {{ t("edit") }}
          </button>
          <button
            type="button"
            class="table-row-action danger"
            :disabled="busy"
            @click="emit('remove', index)"
          >
            {{ t("delete") }}
          </button>
        </div>
      </div>
      <EmptyState
        v-if="!rows.length"
        compact
        :icon="kind === 'skills' ? 'lucide:book-open' : 'lucide:plug'"
        :title="t(query ? 'noMatches' : kind === 'skills' ? 'emptySkill' : 'emptyMcp')"
      />
    </template>
  </section>
</template>
