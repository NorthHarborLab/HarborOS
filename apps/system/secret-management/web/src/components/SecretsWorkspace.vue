<script setup lang="ts">
import type { DesktopSecretProtectionMode, DesktopSecretScope } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { LockKeyhole, Usb } from "lucide-vue-next";
import { onMounted, watch } from "vue";
import { secrets } from "../api";
import {
  kindLabel,
  materialIcon,
  secretColumns,
  secretStatusCode,
  status,
} from "../definitions/columns";
import { PAGE_SIZE, RESOURCE } from "../definitions/constants";
import type { SecretData, SecretRow } from "../definitions/types";
import { desktopLocale, t } from "../i18n";
import FolderTree from "./FolderTree.vue";
import SecretDetail from "./SecretDetail.vue";

const props = defineProps<{
  scope: DesktopSecretScope;
  prefix: string;
  keyword: string;
  folders: string[];
  hidden: boolean;
  saving: boolean;
  blocked: boolean;
  canReveal: boolean;
  canCreate: boolean;
  canEdit: boolean;
  canDelete: boolean;
  detail?: { path: string; version: number; data: SecretData };
}>();

const emit = defineEmits<{
  navigate: [path: string];
  collapseFolders: [];
  addFolder: [];
  renameFolder: [];
  removeFolder: [];
  requestReveal: [row: SecretRow, editAfterReveal?: boolean];
  requestDelete: [row: SecretRow];
  closeDetail: [];
  editDetail: [];
  error: [caught: unknown];
}>();

function modeBadge(rowMode?: DesktopSecretProtectionMode): string {
  if (rowMode === "usb-key") return t("badge.usbKey");
  if (rowMode === "password") return t("badge.password");
  if (rowMode === "host-key") return t("badge.hostKey");
  return "";
}

async function loadPage({ page }: { page: { currentPage: number; pageSize: number } }) {
  try {
    const response = await secrets.list({
      prefix: props.prefix || undefined,
      view: "keys",
      scope: props.scope,
      search: props.keyword || undefined,
      offset: (page.currentPage - 1) * page.pageSize,
      limit: page.pageSize,
    });
    return { page: { total: response.total }, result: response.items };
  } catch (caught) {
    emit("error", caught);
    return { page: { total: 0 }, result: [] };
  }
}

const [Grid, gridApi] = useVbenVxeGrid<SecretRow>({
  permissionResource: RESOURCE,
  dataRefreshBlocked: () => props.blocked,
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    columns: secretColumns(),
    height: "100%",
    pagerConfig: { enabled: true, pageSize: PAGE_SIZE },
    proxyConfig: { ajax: { query: loadPage } },
    cellConfig: { height: 52 },
    rowConfig: { keyField: "path", isHover: true },
    toolbarConfig: { enabled: false },
  },
});

watch(desktopLocale, () => {
  gridApi.setGridOptions({ columns: secretColumns() });
});

watch(
  () => [props.prefix, props.keyword],
  () => {
    if (gridApi.isMounted) void gridApi.reload();
  },
);

async function query(): Promise<void> {
  if (gridApi.isMounted) await gridApi.query();
}

async function reload(): Promise<void> {
  if (gridApi.isMounted) await gridApi.reload();
}

onMounted(() => {
  if (gridApi.isMounted) void gridApi.reload();
});

defineExpose({ query, reload });
</script>

<template>
  <section class="workspace">
    <FolderTree
      v-if="!hidden"
      :paths="folders"
      :current="prefix"
      :root-label="
        scope === 'service' ? t('toolbar.allServiceSecrets') : t('toolbar.allPersonalSecrets')
      "
      :create="canCreate && !saving"
      :edit="canEdit && !saving"
      :remove="canDelete && !saving"
      @rename="emit('renameFolder')"
      @remove="emit('removeFolder')"
      @select="emit('navigate', $event)"
      @collapse="emit('collapseFolders')"
      @add="emit('addFolder')"
    />
    <div class="grid-shell">
      <Grid>
        <template #name="{ row }">
          <button
            class="row-link"
            type="button"
            :aria-description="row.path"
            :disabled="!canReveal || row.deleted || saving"
            @click="emit('requestReveal', row)"
          >
            <component :is="materialIcon(row.kind)" :size="16" />
            <span>{{ row.name }}</span>
          </button>
        </template>
        <template #kind="{ row }">
          {{ kindLabel(row.kind) }}
          <span v-if="modeBadge(row.protectionMode)" class="password-tag">
            <Usb v-if="row.protectionMode === 'usb-key'" :size="14" />
            <LockKeyhole v-else :size="14" />
            {{ modeBadge(row.protectionMode) }}
          </span>
        </template>
        <template #status="{ row }">
          <span class="key-status" :data-status="secretStatusCode(row)">{{ status(row) }}</span>
        </template>
        <template #operations="{ row }">
          <div
            v-if="!row.isDirectory"
            role="group"
            :aria-label="t('row.actions')"
            class="table-row-actions"
          >
            <button
              v-if="canReveal && !row.deleted"
              type="button"
              class="table-row-action"
              @click="emit('requestReveal', row)"
            >
              {{ t("row.reveal") }}
            </button>
            <button
              v-if="canReveal && canEdit && !row.deleted"
              type="button"
              class="table-row-action"
              @click="emit('requestReveal', row, true)"
            >
              {{ t("row.edit") }}
            </button>
            <button
              v-if="canDelete && row.version && !row.deleted"
              data-danger="true"
              type="button"
              class="table-row-action"
              @click="emit('requestDelete', row)"
            >
              {{ t("row.deleteVersion") }}
            </button>
          </div>
        </template>
      </Grid>
    </div>
    <SecretDetail
      v-if="detail"
      :path="detail.path"
      :version="detail.version"
      :data="detail.data"
      :can-edit="canEdit"
      @close="emit('closeDetail')"
      @edit="emit('editDetail')"
    />
  </section>
</template>
