<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { DesktopAiProvider } from "@mistyberry/desktop-sdk";
import { RefreshCw } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { t } from "./labels";
import {
  request,
  targets,
  updated,
  type Manager,
  type Kind,
  type Section,
  type Entry,
  type Plan,
  type Snapshot,
  type Target,
} from "./profile";
import EnginePanel from "./EnginePanel.vue";
import ResourceEditor from "./ResourceEditor.vue";
import ResourceList from "./ResourceList.vue";
import SyncPanel from "./SyncPanel.vue";
import "./runtime.css";

const props = defineProps<{ section: Section; manager: Manager }>();
const emit = defineEmits<{
  section: [id: Section | "providers"];
  engine: [id: Target];
  provider: [row: DesktopAiProvider];
}>();
const state = ref<Snapshot>();
const plan = ref<Plan>();
const busy = ref(false);
const error = ref("");
const formError = ref("");
const editor = ref<{ kind: Kind; index: number; remove: boolean }>();
const editable = computed(
  () => props.manager.editable("cliEngines") && state.value?.canWrite === true,
);
const info = computed(() => props.section === "auth" || props.section === "engines");
const probing = computed(
  () =>
    props.manager.cliProbeLoading.value ||
    targets.some((id) => props.manager.cliCatalogLoading.value[id]),
);
const hints = {
  engines: "enginesHint",
  skills: "skillsHint",
  mcp: "mcpHint",
  auth: "authHint",
  sync: "syncHint",
} as const;
let generation = 0;
function message(e: unknown) {
  return e instanceof Error ? e.message : t("unavailable");
}

async function probe(force: boolean) {
  const manager = props.manager;
  if (force) {
    manager.clearCatalogs();
    if (!(await manager.loadCliEngines(true))) return;
  }
  await Promise.all(
    targets.map(async (id) => {
      if (!manager.cliEngineSettings.value.some((item) => item.code === id && item.enabled)) return;
      if (force || !manager.cliCatalogs.value[id]) await manager.loadCliCatalog(id, force);
    }),
  );
}

async function load(force = false) {
  const current = ++generation;
  error.value = "";
  plan.value = undefined;
  state.value = undefined;
  busy.value = true;
  if (info.value && (force || props.section === "auth")) void probe(force);
  try {
    const result = await request<Snapshot>(props.manager, "");
    if (current !== generation) return;
    state.value = result;
    if (props.section === "sync") {
      const preview = await request<Plan>(props.manager, "plan", { version: result.version });
      if (current === generation) plan.value = preview;
    }
  } catch (e) {
    if (current === generation) error.value = message(e);
  } finally {
    if (current === generation) busy.value = false;
  }
}
watch(
  () => props.section,
  () => {
    editor.value = undefined;
    void load();
  },
  { immediate: true },
);

function begin(kind: Kind, index: number, remove = false) {
  formError.value = "";
  editor.value = { kind, index, remove };
}
async function save(value?: Entry) {
  const current = editor.value,
    snapshot = state.value;
  if (!current || !snapshot || !editable.value || busy.value) return;
  const id = ++generation;
  busy.value = true;
  formError.value = "";
  try {
    const profile = updated(snapshot.profile, current.kind, current.index, value);
    const result = await request<Snapshot>(props.manager, "save", {
      version: snapshot.version,
      profile,
    });
    if (id !== generation) return;
    state.value = result;
    editor.value = undefined;
    error.value = "";
    await props.manager.feedback.tip.success(t("saved"));
  } catch (e) {
    if (id === generation) formError.value = message(e);
  } finally {
    if (id === generation) busy.value = false;
  }
}
async function apply() {
  if (!state.value || !plan.value?.reviewId || plan.value.blocked || busy.value || !editable.value)
    return;
  const id = ++generation;
  busy.value = true;
  const { reviewId } = plan.value;
  plan.value = undefined;
  try {
    const result = await request<{ applied: boolean }>(props.manager, "apply", {
      version: state.value.version,
      reviewId,
    });
    if (!result.applied) throw new Error(t("unavailable"));
    props.manager.clearCatalogs();
    await props.manager.feedback.tip.success(t("applied"));
    if (id === generation) await load();
  } catch (e) {
    if (id === generation) error.value = message(e);
  } finally {
    if (id === generation) busy.value = false;
  }
}
</script>
<template>
  <div class="runtime-center" :data-testid="'runtime-' + section">
    <header class="runtime-line runtime-header">
      <div class="runtime-grow">
        <h2>{{ t(section) }}</h2>
        <p class="muted">{{ t(hints[section]) }}</p>
      </div>
      <button
        class="button"
        type="button"
        :disabled="busy || (info && probing)"
        @click="load(true)"
      >
        <RefreshCw :size="14" :class="{ spinning: busy || (info && probing) }" />{{
          t(section === "sync" ? "preview" : info ? "refreshLive" : "refresh")
        }}
      </button>
    </header>
    <div :key="section" class="runtime-content">
      <p v-if="error" role="alert" class="runtime-error">{{ error }}</p>
      <p v-if="!info && state && !editable" class="runtime-warning">{{ t("noWrite") }}</p>
      <p v-if="busy && !state && !info" class="muted" role="status">{{ t("busy") }}</p>
      <EnginePanel
        v-if="section === 'auth' || section === 'engines'"
        :manager="manager"
        :snapshot="state"
        :auth="section === 'auth'"
        @engine="emit('engine', $event)"
        @provider="emit('provider', $event)"
        @providers="emit('section', 'providers')"
      />
      <ResourceList
        v-else-if="section === 'skills' || section === 'mcp'"
        :kind="section"
        :manager="manager"
        :snapshot="state"
        :busy="busy"
        :editable="editable"
        @engine="emit('engine', $event)"
        @sync="emit('section', 'sync')"
        @edit="begin(section as Kind, $event)"
        @remove="begin(section as Kind, $event, true)"
      />
      <SyncPanel
        v-else-if="state"
        :snapshot="state"
        :plan="plan"
        :busy="busy"
        :editable="editable"
        @apply="apply"
      />
    </div>
    <template v-if="state && editor">
      <FormModal
        v-if="editor.remove"
        :open="true"
        :title="t('removeTitle')"
        :busy="busy"
        :busy-text="t('busy')"
        :confirm-text="t('delete')"
        :show-reset="false"
        :maximizable="false"
        initial-focus="cancel"
        @cancel="editor = undefined"
        @confirm="save()"
      >
        <p>{{ t("removeHint", { name: state.profile[editor.kind][editor.index]?.name ?? "" }) }}</p>
        <p v-if="formError" role="alert" class="runtime-error">{{ formError }}</p>
      </FormModal>
      <ResourceEditor
        v-else
        :index="editor.index"
        :kind="editor.kind"
        :profile="state.profile"
        :busy="busy"
        :error="formError"
        @cancel="editor = undefined"
        @save="save"
      />
    </template>
  </div>
</template>
