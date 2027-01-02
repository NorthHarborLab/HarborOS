<script setup lang="ts">
import {
  AppLoadingOverlay,
  AppSidebarLayout,
  EmptyState,
  useAppLoading,
  useMistyBerryDesktop,
  useWindowSettings,
  type AppNavItem,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import { Download, RefreshCw } from "lucide-vue-next";
import { computed, defineAsyncComponent, onBeforeUnmount, onMounted, ref } from "vue";
import { createLogsApi, errorMessage } from "./api";
import JournalMaintenance from "./components/JournalMaintenance.vue";
import JournalWorkspace from "./components/JournalWorkspace.vue";
import LogScheduleModal from "./components/LogScheduleModal.vue";
import { defaultFilters } from "./definitions/constants";
import type { View } from "./definitions/types";
import { t } from "./i18n";
import { intentFilters, timestamp } from "./journal";

const ToolsWorkspace = defineAsyncComponent(() => import("./components/ToolsWorkspace.vue"));

const { client, feedback, readyPromise } = useMistyBerryDesktop({
  onWindowOpened: receive,
});
const bootLoading = useAppLoading({ delayMs: 100 });
const api = createLogsApi(client);

const view = ref<View>("journal");
const navCollapsed = ref(false);
const filters = ref({ ...defaultFilters });
const allowed = ref(false);
const checked = ref(false);
const canManage = ref(false);
const scheduleOpen = ref(false);
const status = ref("");

const journalRef = ref<InstanceType<typeof JournalWorkspace>>();
const toolsRef = ref<{ refresh: () => Promise<void> }>();

const journalLive = ref(false);
const journalCanExport = ref(false);
const journalConnected = ref(false);
const toolsBusy = ref(false);
const toolsCapturedAt = ref("");

let revision = 0;
let closed = false;

const navItems = computed<readonly AppNavItem[]>(() => [
  { id: "journal", label: t("navJournal"), icon: "lucide:scroll-text" },
  { id: "tools", label: t("navTools"), icon: "lucide:blocks" },
]);

useWindowSettings(client, {
  enabled: () => allowed.value,
  open: scheduleOpen,
  label: () => t("scheduleSettingsLabel"),
});

function receive(params?: DesktopOpenParams) {
  const next = intentFilters(params);
  if (!next) return;
  filters.value = next;
  view.value = "journal";
}

async function checkPermission(notifyOnFailure = false) {
  const current = ++revision;
  try {
    canManage.value = false;
    const [access, manage] = await Promise.all([api.canRead(), api.canManage().catch(() => false)]);
    if (current !== revision) return;
    allowed.value = access;
    checked.value = true;
    canManage.value = access && manage;
    status.value = access ? "" : t("readDenied");
    if (!access) {
      scheduleOpen.value = false;
      filters.value = { ...defaultFilters };
    }
  } catch (error) {
    if (current !== revision) return;
    allowed.value = false;
    checked.value = true;
    scheduleOpen.value = false;
    status.value = errorMessage(error, t("permissionCheckFailed"));
    if (notifyOnFailure) {
      void feedback.notifyError(error, t("permissionCheckFailed"));
    }
  }
}

function close() {
  closed = true;
  revision++;
  allowed.value = false;
  checked.value = true;
  scheduleOpen.value = false;
  status.value = t("sessionEnded");
}

let stopSessionEnded: (() => void) | undefined;
let stopPermChanged: (() => void) | undefined;

onMounted(async () => {
  stopSessionEnded = client.on("session-ended", close);
  const release = bootLoading.start(t("connectingDesktop"));
  try {
    const context = await readyPromise;
    if (closed) return;
    receive(context.params);
    stopPermChanged = client.on("permissions-changed", () => {
      void checkPermission(false);
    });
    await checkPermission(true);
  } catch (error) {
    if (!closed) {
      checked.value = true;
      status.value = errorMessage(error, t("connectDesktopFailed"));
      void feedback.notifyError(error, t("connectDesktopFailed"));
    }
  } finally {
    release();
  }
});

onBeforeUnmount(() => {
  stopSessionEnded?.();
  stopPermChanged?.();
  close();
});
</script>

<template>
  <main class="logs-app">
    <template v-if="allowed">
      <AppSidebarLayout
        v-model="view"
        v-model:collapsed="navCollapsed"
        :items="navItems"
        :content-padding="false"
        :loading="bootLoading.visible.value"
        :loading-text="t('connectingDesktop')"
        persistence-key="host-logs.sidebar"
      >
        <template #toolbar>
          <span class="view-context">{{
            view === "journal" ? t("contextJournal") : t("contextTools")
          }}</span>
          <div class="toolbar-actions">
            <template v-if="view === 'journal'">
              <label class="live">
                <input v-model="journalLive" type="checkbox" />{{ t("liveFollow") }}
              </label>
              <button
                type="button"
                class="button"
                :disabled="!journalCanExport"
                @click="journalRef?.exportLogs()"
              >
                <Download :size="14" />{{ t("exportText") }}
              </button>
              <JournalMaintenance
                v-if="canManage"
                :logs="api.logs"
                :elevate="api.elevate"
                :connected="journalConnected"
                :feedback="feedback"
                @cleaned="journalRef?.refresh()"
              />
            </template>
            <template v-else>
              <span v-if="toolsCapturedAt" class="captured">{{
                t("capturedAt", { time: timestamp(toolsCapturedAt) })
              }}</span>
              <button
                type="button"
                class="button"
                :disabled="toolsBusy"
                @click="toolsRef?.refresh()"
              >
                <RefreshCw :size="14" />{{ toolsBusy ? t("inspecting") : t("refreshInspect") }}
              </button>
            </template>
          </div>
        </template>

        <JournalWorkspace
          v-if="view === 'journal'"
          ref="journalRef"
          v-model="filters"
          v-model:live="journalLive"
          :logs="api.logs"
          :feedback="feedback"
          @update:can-export="journalCanExport = $event"
          @update:connected="journalConnected = $event"
        />
        <ToolsWorkspace
          v-else
          ref="toolsRef"
          :api="api"
          :feedback="feedback"
          @state-change="
            toolsBusy = $event.loading;
            toolsCapturedAt = $event.capturedAt;
          "
        />
      </AppSidebarLayout>
    </template>

    <div v-else-if="checked" class="empty">
      <EmptyState icon="lucide:scroll-text" :title="status || t('readDenied')" />
    </div>

    <AppLoadingOverlay
      v-if="!allowed"
      :visible="bootLoading.visible.value"
      :text="t('connectingDesktop')"
    />

    <LogScheduleModal
      :open="scheduleOpen"
      :logs="api.logs"
      :elevate="api.elevate"
      :can-manage="canManage"
      @close="scheduleOpen = false"
      @saved="void feedback.tip.success($event)"
    />
  </main>
</template>
