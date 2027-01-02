<script setup lang="ts">
import { desktopFrameworkDataLinks, type DesktopResourceSort } from "@mistyberry/desktop-sdk";
import { resourceFilterItems, type ResourceFilterDraft } from "@mistyberry/desktop-sdk/ui/query";
import { ActiveFilterBar, activeFilterItems } from "@mistyberry/desktop-sdk/ui/grid";
import FeedbackToast from "@mistyberry/desktop-sdk/ui/FeedbackToast.vue";
import { Plus, RefreshCw, Search, ServerCog, SlidersHorizontal, UsersRound } from "lucide-vue-next";
import DynamicFilterDialog from "@mistyberry/desktop-sdk/ui/query/DynamicFilterDialog.vue";
import { computed, onBeforeUnmount, ref } from "vue";
import type { MoreAction } from "./definitions/rowActions";
import { userName } from "./definitions/format";
import UserDirectoryPane from "./components/UserDirectoryPane.vue";
import UserDetailPane from "./components/UserDetailPane.vue";
import UserGovernanceModal from "./components/UserGovernanceModal.vue";
import SensitiveActionModal from "./components/SensitiveActionModal.vue";
import TemporaryPasswordModal from "./components/TemporaryPasswordModal.vue";
import UserEditor from "./components/UserEditor.vue";
import type { PersonRow, SensitivePersonInput } from "./definitions/types";
import { useUserManagement } from "./useUserManagement";

const manager = useUserManagement();

const { selected, selectedId, rows, total, page, loading, sort, queryOpen, governanceTarget } =
  manager;
const keyword = ref("");
const menuOpen = ref(false);
const busy = computed(() => loading.value || manager.saving.value || manager.syncingLinux.value);
const pending = ref(false);
const links = desktopFrameworkDataLinks();
const unsubscribe = links?.subscribe((event) => {
  if (event.resource === "identity.person") pending.value = true;
});
onBeforeUnmount(() => unsubscribe?.());
function selectAction(row: PersonRow, action: MoreAction) {
  if (action === "sessions" || action === "devices") {
    if (manager.access[action].read) governanceTarget.value = { kind: action, row };
  } else manager.beginSensitive(action, row);
}
function deny(action: "read" | "revoke", message: string) {
  if (governanceTarget.value) manager.denyGovernance(governanceTarget.value.kind, action, message);
}

const filters = computed(() => [
  ...activeFilterItems([
    {
      key: "search",
      label: "关键词",
      value: manager.search.value,
      clear: () => {
        manager.search.value = "";
        keyword.value = "";
      },
    },
    {
      key: "archived",
      label: "归档范围",
      value: manager.archived.value ? "包含已归档" : "",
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
    <aside class="user-toast-portal">
      <FeedbackToast :notice="manager.toast.notice.value" @dismiss="manager.toast.dismiss" />
    </aside>
    <div v-if="manager.error.value" class="banner error" role="alert">
      {{ manager.error.value }}
    </div>

    <template v-if="manager.ready.value && manager.actions.read">
      <header class="user-toolbar">
        <form class="search-box" role="search" @submit.prevent="submitSearch">
          <Search :size="14" />
          <input v-model="keyword" aria-label="搜索用户" placeholder="用户名、显示名称或手机号" />
          <button class="icon-button" type="submit" aria-label="查询用户">
            <Search :size="14" />
          </button>
        </form>
        <label class="check-field"
          ><input
            v-model="manager.archived.value"
            type="checkbox"
            @change="reload"
          />显示已归档</label
        >
        <button
          v-if="manager.querySchema.value"
          type="button"
          class="button"
          @click="queryOpen = true"
        >
          <SlidersHorizontal :size="14" />高级筛选
        </button>
        <span class="grid-feedback" role="status">{{
          pending ? "数据已变化，请刷新" : manager.success.value
        }}</span>
        <button
          class="button"
          type="button"
          :disabled="busy || menuOpen"
          aria-label="刷新用户"
          @click="preservePage"
        >
          <RefreshCw :size="14" />刷新
        </button>
        <button
          v-if="manager.actions.create || manager.actions.edit"
          class="button"
          type="button"
          :disabled="busy"
          data-testid="sync-linux-users"
          @click="syncLinux"
        >
          <ServerCog :size="14" />{{ manager.syncingLinux.value ? "同步中…" : "同步宿主机用户" }}
        </button>
        <button
          v-if="manager.actions.create"
          class="button primary"
          type="button"
          :disabled="busy"
          data-testid="create-user"
          @click="manager.beginCreate"
        >
          <Plus :size="14" />新建用户
        </button>
      </header>
      <ActiveFilterBar :items="filters" :on-change="reload" />
      <div v-if="selected" class="user-workspace" :aria-busy="loading">
        <UserDirectoryPane
          :rows="rows"
          :selected-id="selectedId"
          :page="page"
          :total="total"
          :schema="manager.querySchema.value"
          :sort="sort"
          :dictionaries="manager.client.enumDictionaries"
          :busy="busy"
          @select="selectedId = $event"
          @page="manager.queryUsers"
          @sort="changeSort"
        />
        <UserDetailPane
          :key="selected.id"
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
      </div>
      <section v-else-if="!loading && !manager.error.value" class="empty-workspace" role="status">
        <UsersRound :size="32" />{{ filters.length ? "未找到匹配的用户" : "暂无用户" }}
        <button v-if="filters.length" class="button" type="button" @click="resetFilters">
          清空筛选条件
        </button>
      </section>
    </template>
    <section
      v-if="(!manager.ready.value || loading) && !selected && !manager.error.value"
      class="empty-workspace"
      role="status"
    >
      正在加载用户目录…
    </section>
    <UserGovernanceModal
      v-if="governanceTarget"
      :key="manager.access[governanceTarget.kind].fields.join(',')"
      :client="manager.client"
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
      title="筛选用户"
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
      :error="manager.editorError.value"
      @cancel="manager.closeEditor"
      @reset="manager.resetEditor"
      @submit="save"
    />
    <SensitiveActionModal
      :open="manager.sensitiveOpen.value"
      :busy="manager.saving.value"
      :action="manager.sensitiveAction.value"
      :target-name="userName(manager.sensitiveTarget.value)"
      :error="manager.sensitiveError.value"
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
