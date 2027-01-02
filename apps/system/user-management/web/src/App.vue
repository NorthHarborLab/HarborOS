<script setup lang="ts">
import {
  AppPageTransition,
  AppSinglePageLayout,
  AppSplitPaneLayout,
  EmptyState,
  desktopFrameworkDataLinks,
  type DesktopResourceSort,
} from "@mistyberry/desktop-sdk";
import { ActiveFilterBar, activeFilterItems } from "@mistyberry/desktop-sdk/ui/grid";
import { resourceFilterItems, type ResourceFilterDraft } from "@mistyberry/desktop-sdk/ui/query";
import DynamicFilterDialog from "@mistyberry/desktop-sdk/ui/query/DynamicFilterDialog.vue";
import { Plus, RefreshCw, Search, ServerCog, SlidersHorizontal } from "lucide-vue-next";
import { computed, onBeforeUnmount, ref } from "vue";
import SensitiveActionModal from "./components/SensitiveActionModal.vue";
import TemporaryPasswordModal from "./components/TemporaryPasswordModal.vue";
import UserDetailPane from "./components/UserDetailPane.vue";
import UserDirectoryPane from "./components/UserDirectoryPane.vue";
import UserEditor from "./components/UserEditor.vue";
import UserGovernanceModal from "./components/UserGovernanceModal.vue";
import { userName } from "./definitions/format";
import type { MoreAction } from "./definitions/rowActions";
import type { PersonRow, SensitivePersonInput } from "./definitions/types";
import { t } from "./i18n";
import { useUserManagement } from "./useUserManagement";

const manager = useUserManagement();

const { selected, selectedId, rows, total, page, loading, sort, queryOpen, governanceTarget } =
  manager;
const keyword = ref("");
const menuOpen = ref(false);
const activePane = ref<"list" | "detail">("list");
const busy = computed(() => loading.value || manager.saving.value || manager.syncingLinux.value);
const pending = ref(false);

const links = desktopFrameworkDataLinks();
const unsubscribe = links?.subscribe((event) => {
  if (event.resource === "identity.person") pending.value = true;
});
onBeforeUnmount(() => unsubscribe?.());

function selectUser(id: string, openDetail?: () => void) {
  selectedId.value = id;
  openDetail?.();
}

function selectAction(row: PersonRow, action: MoreAction) {
  if (action === "sessions" || action === "devices") {
    if (manager.access[action].read) governanceTarget.value = { kind: action, row };
  } else {
    manager.beginSensitive(action, row);
  }
}

function deny(action: "read" | "revoke", message: string) {
  if (governanceTarget.value) manager.denyGovernance(governanceTarget.value.kind, action, message);
}

const filters = computed(() => [
  ...activeFilterItems([
    {
      key: "search",
      label: t("filterKeywordLabel"),
      value: manager.search.value,
      clear: () => {
        manager.search.value = "";
        keyword.value = "";
      },
    },
    {
      key: "archived",
      label: t("filterArchiveScopeLabel"),
      value: manager.archived.value ? t("filterIncludeArchivedValue") : "",
      clear: () => {
        manager.archived.value = false;
      },
    },
  ]),
  ...resourceFilterItems(manager.querySchema.value ?? undefined, manager.queryDraft.value),
]);

function submitSearch() {
  manager.search.value = keyword.value.trim();
  return reload();
}
function resetFilters() {
  for (const filter of filters.value) filter.clear();
  return reload();
}
function changeSort(value: DesktopResourceSort[]) {
  sort.value = value;
  return reload();
}
async function applyQuery(_: unknown, draft: ResourceFilterDraft): Promise<void> {
  manager.queryDraft.value = draft;
  queryOpen.value = false;
  await reload();
}

function reload() {
  pending.value = false;
  return manager.queryUsers(1);
}
function preservePage() {
  pending.value = false;
  return manager.queryUsers();
}

async function save(): Promise<void> {
  if (await manager.save()) await preservePage();
}

async function setActive(row: PersonRow, active: boolean): Promise<void> {
  if (await manager.setActive(row, active)) await preservePage();
}

async function submitSensitive(value: SensitivePersonInput): Promise<void> {
  if (await manager.submitSensitive(value)) await preservePage();
}

async function syncLinux(): Promise<void> {
  if (await manager.syncLinuxUsers()) await preservePage();
}
</script>
<template>
  <main class="user-management" data-testid="user-management">
    <template v-if="!manager.ready.value || manager.actions.read">
      <AppSplitPaneLayout
        v-model:active-pane="activePane"
        :list-width="296"
        :min-list-width="244"
        :max-list-width="380"
        :collapse-breakpoint="600"
        :has-selection="Boolean(selected)"
        :loading="manager.appLoading.visible.value"
        :loading-text="manager.appLoading.text.value || t('loadingDirectory')"
        :back-label="t('backToDirectory')"
      >
        <template #toolbar>
          <div class="user-toolbar-inner">
            <form class="search-box" role="search" @submit.prevent="submitSearch">
              <Search :size="14" />
              <input
                v-model="keyword"
                :aria-label="t('searchUsersAria')"
                :placeholder="t('searchUsersPlaceholder')"
              />
              <button class="icon-button" type="submit" :aria-label="t('queryUsersAria')">
                <Search :size="14" />
              </button>
            </form>
            <label class="check-field">
              <input v-model="manager.archived.value" type="checkbox" @change="reload" />
              <span>{{ t("showArchived") }}</span>
            </label>
            <button
              v-if="manager.querySchema.value"
              type="button"
              class="button"
              @click="queryOpen = true"
            >
              <SlidersHorizontal :size="14" />{{ t("advancedFilter") }}
            </button>
            <span class="grid-feedback" role="status">{{
              pending ? t("dataChangedRefreshHint") : ""
            }}</span>
            <button
              class="button"
              type="button"
              :disabled="busy || menuOpen"
              :aria-label="t('refreshUsersAria')"
              @click="preservePage"
            >
              <RefreshCw :size="14" />{{ t("refresh") }}
            </button>
            <button
              v-if="manager.actions.create || manager.actions.edit"
              class="button"
              type="button"
              :disabled="busy"
              data-testid="sync-linux-users"
              @click="syncLinux"
            >
              <ServerCog :size="14" />{{
                manager.syncingLinux.value ? t("syncingLinux") : t("syncLinuxUsers")
              }}
            </button>
            <button
              v-if="manager.actions.create"
              class="button primary"
              type="button"
              :disabled="busy"
              data-testid="create-user"
              @click="manager.beginCreate"
            >
              <Plus :size="14" />{{ t("createUser") }}
            </button>
          </div>
        </template>

        <template #list="{ openDetail }">
          <ActiveFilterBar v-if="filters.length" :items="filters" :on-change="reload" />
          <UserDirectoryPane
            v-if="rows.length"
            :rows="rows"
            :selected-id="selectedId"
            :page="page"
            :total="total"
            :schema="manager.querySchema.value"
            :sort="sort"
            :dictionaries="manager.client.enumDictionaries"
            :busy="busy"
            @select="selectUser($event, openDetail)"
            @page="manager.queryUsers"
            @sort="changeSort"
          />
          <EmptyState
            v-else-if="manager.ready.value && !loading"
            icon="lucide:users-round"
            :title="filters.length ? t('noMatchingUsers') : t('noUsers')"
          >
            <button v-if="filters.length" class="button" type="button" @click="resetFilters">
              {{ t("clearFilters") }}
            </button>
          </EmptyState>
        </template>

        <template #detail>
          <AppPageTransition v-if="selected" :page-key="selected.id" direction="vertical">
            <UserDetailPane
              :user="selected"
              :roles="manager.roles.value"
              :can-read-roles="manager.canReadRoles.value"
              :actions="manager.actions"
              :access="manager.access"
              :busy="busy"
              :dictionaries="manager.client.enumDictionaries"
              @edit="manager.beginEdit(selected)"
              @toggle="setActive(selected, !selected.isActive)"
              @menu="menuOpen = $event"
              @select="selectAction(selected, $event)"
            />
          </AppPageTransition>
        </template>

        <template #empty>
          <EmptyState
            v-if="manager.ready.value && !loading"
            icon="lucide:users-round"
            :title="
              rows.length
                ? t('selectUserPrompt')
                : filters.length
                  ? t('noMatchingUsers')
                  : t('noUsers')
            "
          >
            <button
              v-if="!rows.length && filters.length"
              class="button"
              type="button"
              @click="resetFilters"
            >
              {{ t("clearFilters") }}
            </button>
          </EmptyState>
        </template>
      </AppSplitPaneLayout>
    </template>

    <AppSinglePageLayout v-else>
      <EmptyState icon="lucide:shield-off" :title="t('noReadPermission')" />
    </AppSinglePageLayout>

    <UserGovernanceModal
      v-if="governanceTarget"
      :key="manager.access[governanceTarget.kind].fields.join(',')"
      :client="manager.client"
      :feedback="manager.feedback"
      :kind="governanceTarget.kind"
      :access="manager.access[governanceTarget.kind]"
      :account-id="governanceTarget.row.id"
      :user-name="userName(governanceTarget.row)"
      @close="governanceTarget = undefined"
      @denied="deny"
    />
    <DynamicFilterDialog
      v-if="manager.querySchema.value"
      :open="queryOpen"
      :schema="manager.querySchema.value"
      :value="manager.queryDraft.value"
      :title="t('filterDialogTitle')"
      @cancel="queryOpen = false"
      @apply="applyQuery"
    />
    <UserEditor
      v-model="manager.draft.value"
      :open="manager.editorOpen.value"
      :busy="manager.saving.value"
      :creating="manager.creating.value"
      :user="manager.editingUser.value"
      :current-user="manager.currentUser.value"
      :editable-fields="manager.editableFields.value"
      :readable-fields="manager.readableFields.value"
      :roles="manager.roles.value"
      @cancel="manager.closeEditor"
      @reset="manager.resetEditor"
      @submit="save"
    />
    <SensitiveActionModal
      :open="manager.sensitiveOpen.value"
      :busy="manager.saving.value"
      :action="manager.sensitiveAction.value"
      :target-name="userName(manager.sensitiveTarget.value)"
      @cancel="manager.closeSensitive"
      @confirm="submitSensitive"
    />
    <TemporaryPasswordModal
      :open="manager.passwordOpen.value"
      :password="manager.temporaryPassword.value"
      @close="manager.closePassword"
    />
  </main>
</template>
