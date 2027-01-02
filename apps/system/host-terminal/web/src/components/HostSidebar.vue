<script setup lang="ts">
import { AppIcon, type DesktopRemoteHostItem } from "@mistyberry/desktop-sdk";
import {
  ChevronDown,
  ChevronRight,
  Folder,
  FolderOpen,
  LayoutGrid,
  Plus,
  Search,
  Server,
  SquareTerminal,
} from "lucide-vue-next";
import { computed, reactive, ref } from "vue";
import { ALL_HOST_GROUPS } from "../definitions/constants";
import {
  filterRemoteHosts,
  formatHostEndpoint,
  groupRemoteHosts,
} from "../definitions/hostHelpers";
import { operationMessage } from "../operationMessages";

const props = defineProps<{
  collapsed: boolean;
  overview: boolean;
  hosts: DesktopRemoteHostItem[];
  activeHostId?: string;
  canConnect: boolean;
  canManageRemote: boolean;
  selectedGroup: string;
}>();

const emit = defineEmits<{
  "update:collapsed": [collapsed: boolean];
  "update:selectedGroup": [group: string];
  "select-overview": [];
  "open-local-user": [];
  "connect-remote": [host: DesktopRemoteHostItem];
  "open-remote-files": [host: DesktopRemoteHostItem];
  "create-remote": [];
}>();

const search = ref("");
const collapsedGroups = reactive(new Set<string>());
const groups = computed(() =>
  groupRemoteHosts(
    props.overview ? props.hosts : filterRemoteHosts(props.hosts, { search: search.value }),
  ),
);

function toggleGroup(group: string): void {
  if (collapsedGroups.has(group)) {
    collapsedGroups.delete(group);
  } else {
    collapsedGroups.add(group);
  }
}

function selectAllOverview(): void {
  emit("update:selectedGroup", ALL_HOST_GROUPS);
  emit("select-overview");
}

function hostItemLabel(host: DesktopRemoteHostItem): string {
  return `${host.name} · ${formatHostEndpoint(host)}`;
}
</script>

<template>
  <aside
    class="ht-sidebar"
    :class="{ 'is-collapsed': collapsed }"
    :data-collapsed="collapsed ? 'true' : 'false'"
    :aria-label="operationMessage('sidebarNavLabel')"
    data-testid="host-terminal-sidebar"
  >
    <template v-if="collapsed">
      <div class="ht-rail-top">
        <button
          type="button"
          class="ht-rail-btn"
          :class="{ 'is-active': overview }"
          :aria-current="overview ? 'true' : undefined"
          :aria-label="operationMessage('sidebarOverview')"
          :title="operationMessage('sidebarOverview')"
          data-testid="sidebar-rail-overview"
          @click="emit('select-overview')"
        >
          <span class="ht-rail-indicator" aria-hidden="true" />
          <AppIcon name="lucide:layout-grid" :size="18" />
        </button>

        <button
          type="button"
          class="ht-rail-btn"
          :disabled="!canConnect"
          :aria-label="operationMessage('sidebarLocalTerminal')"
          :title="operationMessage('sidebarLocalTerminal')"
          data-testid="open-local-user-terminal"
          @click="emit('open-local-user')"
        >
          <span class="ht-rail-indicator" aria-hidden="true" />
          <AppIcon name="lucide:square-terminal" :size="18" />
        </button>

        <button
          v-if="canManageRemote"
          type="button"
          class="ht-rail-btn"
          :aria-label="operationMessage('sidebarCreateHost')"
          :title="operationMessage('sidebarCreateHost')"
          data-testid="sidebar-rail-create-host"
          @click="emit('create-remote')"
        >
          <span class="ht-rail-indicator" aria-hidden="true" />
          <AppIcon name="lucide:plus" :size="18" />
        </button>
      </div>

      <div v-if="hosts.length > 0" class="ht-rail-divider" role="separator" />

      <nav class="ht-rail-hosts" :aria-label="operationMessage('sidebarGroupNav')">
        <button
          v-for="item in hosts"
          :key="item.id"
          type="button"
          class="ht-rail-btn"
          :class="{ 'is-active': !overview && item.id === activeHostId }"
          :aria-current="!overview && item.id === activeHostId ? 'true' : undefined"
          :disabled="!canConnect"
          :aria-label="hostItemLabel(item)"
          :title="hostItemLabel(item)"
          :data-testid="'sidebar-connect-host-' + item.id"
          @click="emit('connect-remote', item)"
        >
          <span class="ht-rail-indicator" aria-hidden="true" />
          <AppIcon name="lucide:server" :size="18" />
        </button>
      </nav>

      <div class="ht-sidebar-footer">
        <button
          type="button"
          class="ht-rail-btn ht-sidebar-toggle"
          :aria-expanded="false"
          :aria-label="operationMessage('sidebarExpand')"
          :title="operationMessage('sidebarExpand')"
          data-testid="sidebar-toggle-btn"
          @click="emit('update:collapsed', false)"
        >
          <AppIcon name="lucide:panel-left-open" :size="16" />
        </button>
      </div>
    </template>

    <template v-else>
      <button
        type="button"
        class="button ht-local"
        :disabled="!canConnect"
        :title="operationMessage('sidebarLocalTerminal')"
        data-testid="open-local-user-terminal"
        @click="emit('open-local-user')"
      >
        <SquareTerminal :size="16" />
        <span>{{ operationMessage("sidebarLocalTerminal") }}</span>
      </button>

      <div class="ht-sidebar-heading">
        <strong>{{ operationMessage("sidebarSshHosts") }}</strong>
        <button
          v-if="canManageRemote"
          type="button"
          class="ht-icon"
          :aria-label="operationMessage('sidebarCreateHost')"
          :title="operationMessage('sidebarCreateHost')"
          @click="emit('create-remote')"
        >
          <Plus :size="16" />
        </button>
      </div>

      <label v-if="!overview" class="ht-search-form compact">
        <Search :size="16" />
        <input
          v-model="search"
          type="search"
          :aria-label="operationMessage('sidebarSearchHost')"
          :placeholder="operationMessage('sidebarSearchHost')"
          data-testid="sidebar-host-search"
        />
      </label>

      <nav class="ht-tree" :aria-label="operationMessage('sidebarGroupNav')">
        <button
          type="button"
          class="ht-tree-row"
          :aria-current="overview && selectedGroup === ALL_HOST_GROUPS ? 'true' : undefined"
          @click="selectAllOverview"
        >
          <LayoutGrid v-if="!overview" :size="16" />
          <Server v-else :size="16" />
          <span>{{
            overview ? operationMessage("sidebarAllHosts") : operationMessage("sidebarOverview")
          }}</span>
          <span class="ht-count">({{ hosts.length }})</span>
        </button>

        <div v-for="bucket in groups" :key="bucket.group" class="ht-group">
          <div
            class="ht-tree-row"
            :aria-current="overview && selectedGroup === bucket.group ? 'true' : undefined"
          >
            <button
              type="button"
              class="ht-icon"
              :aria-label="
                collapsedGroups.has(bucket.group)
                  ? operationMessage('sidebarExpandGroup', bucket.group)
                  : operationMessage('sidebarCollapseGroup', bucket.group)
              "
              :title="
                collapsedGroups.has(bucket.group)
                  ? operationMessage('sidebarExpandGroup', bucket.group)
                  : operationMessage('sidebarCollapseGroup', bucket.group)
              "
              :aria-expanded="!collapsedGroups.has(bucket.group)"
              @click="toggleGroup(bucket.group)"
            >
              <ChevronRight v-if="collapsedGroups.has(bucket.group)" :size="14" />
              <ChevronDown v-else :size="14" />
            </button>
            <button
              type="button"
              class="ht-tree-name"
              :title="bucket.group"
              @click="
                overview ? emit('update:selectedGroup', bucket.group) : toggleGroup(bucket.group)
              "
            >
              <Folder :size="16" />
              <span>{{ bucket.group }}</span>
              <span v-if="overview" class="ht-count">({{ bucket.items.length }})</span>
            </button>
          </div>
          <div v-show="!collapsedGroups.has(bucket.group)" class="ht-children">
            <div
              v-for="item in bucket.items"
              :key="item.id"
              class="ht-tree-row"
              :aria-current="!overview && item.id === activeHostId ? 'true' : undefined"
            >
              <button
                type="button"
                class="ht-tree-name"
                :disabled="!canConnect"
                :title="hostItemLabel(item)"
                :aria-description="hostItemLabel(item)"
                :data-testid="'sidebar-connect-host-' + item.id"
                @click="emit('connect-remote', item)"
              >
                <Server :size="14" />
                <span>{{ item.name }}</span>
              </button>
              <button
                type="button"
                class="ht-icon ht-files"
                :aria-label="operationMessage('sidebarOpenSftp', item.name)"
                :title="operationMessage('sidebarOpenSftp', item.name)"
                @click="emit('open-remote-files', item)"
              >
                <FolderOpen :size="14" />
              </button>
            </div>
          </div>
        </div>

        <p v-if="!groups.length" class="ht-muted">
          {{
            hosts.length
              ? operationMessage("sidebarNoMatch")
              : operationMessage("sidebarEmptyHosts")
          }}
        </p>
      </nav>

      <div class="ht-sidebar-footer is-expanded">
        <button
          type="button"
          class="ht-sidebar-toggle is-expanded"
          :aria-expanded="true"
          :aria-label="operationMessage('sidebarCollapse')"
          :title="operationMessage('sidebarCollapse')"
          data-testid="sidebar-toggle-btn"
          @click="emit('update:collapsed', true)"
        >
          <AppIcon name="lucide:panel-left-close" :size="16" />
          <span>{{ operationMessage("sidebarCollapse") }}</span>
        </button>
      </div>
    </template>
  </aside>
</template>
