<script setup lang="ts">
import type { DesktopRemoteHostItem } from "@mistyberry/desktop-sdk";
import {
  ChevronDown,
  ChevronRight,
  Folder,
  FolderOpen,
  PanelLeftClose,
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

const props = defineProps<{
  overview: boolean;
  hosts: DesktopRemoteHostItem[];
  activeHostId?: string;
  canConnect: boolean;
  canManageRemote: boolean;
  selectedGroup: string;
}>();
const emit = defineEmits<{
  "update:selectedGroup": [group: string];
  collapse: [];
  "open-local-user": [];
  "connect-remote": [host: DesktopRemoteHostItem];
  "open-remote-files": [host: DesktopRemoteHostItem];
  "create-remote": [];
}>();

const search = ref("");
const collapsed = reactive(new Set<string>());
const groups = computed(() =>
  groupRemoteHosts(
    props.overview ? props.hosts : filterRemoteHosts(props.hosts, { search: search.value }),
  ),
);

function toggle(group: string) {
  if (collapsed.has(group)) collapsed.delete(group);
  else collapsed.add(group);
}
</script>

<template>
  <aside class="ht-sidebar" aria-label="主机导航" data-testid="host-terminal-sidebar">
    <button
      type="button"
      class="button ht-local"
      :disabled="!canConnect"
      data-testid="open-local-user-terminal"
      @click="emit('open-local-user')"
    >
      <SquareTerminal :size="16" />本机终端
    </button>
    <div class="ht-sidebar-heading">
      <strong>SSH 主机</strong>
      <button
        v-if="!overview && canManageRemote"
        type="button"
        class="ht-icon"
        aria-label="新增主机"
        @click="emit('create-remote')"
      >
        <Plus :size="16" />
      </button>
      <button type="button" class="ht-icon" aria-label="收起侧栏" @click="emit('collapse')">
        <PanelLeftClose :size="16" />
      </button>
    </div>
    <label v-if="!overview" class="ht-search-form compact">
      <Search :size="16" />
      <input
        v-model="search"
        type="search"
        aria-label="搜索主机"
        placeholder="搜索主机"
        data-testid="sidebar-host-search"
      />
    </label>
    <nav class="ht-tree" aria-label="SSH 主机分组">
      <button
        v-if="overview"
        type="button"
        class="ht-tree-row"
        :aria-current="selectedGroup === ALL_HOST_GROUPS"
        @click="emit('update:selectedGroup', ALL_HOST_GROUPS)"
      >
        <Server :size="16" />全部主机 <span class="ht-count">({{ hosts.length }})</span>
      </button>
      <div v-for="bucket in groups" :key="bucket.group" class="ht-group">
        <div class="ht-tree-row" :aria-current="overview && selectedGroup === bucket.group">
          <button
            type="button"
            class="ht-icon"
            :aria-label="(collapsed.has(bucket.group) ? '展开 ' : '收起 ') + bucket.group"
            :aria-expanded="!collapsed.has(bucket.group)"
            @click="toggle(bucket.group)"
          >
            <ChevronRight v-if="collapsed.has(bucket.group)" :size="14" /><ChevronDown
              v-else
              :size="14"
            />
          </button>
          <button
            type="button"
            class="ht-tree-name"
            :aria-description="bucket.group"
            @click="overview ? emit('update:selectedGroup', bucket.group) : toggle(bucket.group)"
          >
            <Folder :size="16" /><span>{{ bucket.group }}</span>
            <span v-if="overview" class="ht-count">({{ bucket.items.length }})</span>
          </button>
        </div>
        <div v-show="!collapsed.has(bucket.group)" class="ht-children">
          <div
            v-for="item in bucket.items"
            :key="item.id"
            class="ht-tree-row"
            :aria-current="item.id === activeHostId"
          >
            <button
              type="button"
              class="ht-tree-name"
              :disabled="!canConnect"
              :aria-description="item.name + ' · ' + formatHostEndpoint(item)"
              :data-testid="'sidebar-connect-host-' + item.id"
              @click="emit('connect-remote', item)"
            >
              <Server :size="14" /><span>{{ item.name }}</span>
            </button>
            <button
              type="button"
              class="ht-icon ht-files"
              :aria-label="'文件传输 · ' + item.name"
              @click="emit('open-remote-files', item)"
            >
              <FolderOpen :size="14" />
            </button>
          </div>
        </div>
      </div>
      <p v-if="!groups.length" class="ht-muted">
        {{ hosts.length ? "没有匹配的主机" : "暂无 SSH 主机" }}
      </p>
    </nav>
  </aside>
</template>
