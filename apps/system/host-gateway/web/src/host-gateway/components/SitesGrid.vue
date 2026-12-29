<script setup lang="ts">
import { getSiteColumns } from "../definitions/columns";
import type { Dialog, Site } from "../definitions/types";
import { t } from "../i18n";
import { useGatewayGrid } from "../useGatewayGrid";

const props = defineProps<{ sites: Site[]; canManage: boolean; busy: boolean }>();
const emit = defineEmits<{ open: [dialog: Dialog]; preview: [site: Site] }>();
const Grid = useGatewayGrid<Site>("sites", getSiteColumns, () => props.sites);
</script>

<template>
  <Grid>
    <template #address="{ row }">
      <div class="cell-stack">
        <code>{{ row.domain }}:{{ row.listenPort }}</code>
        <span v-if="row.domainAliases?.length" class="cell-sub">
          {{ t("aliasCount", { count: row.domainAliases.length }) }}
        </span>
      </div>
    </template>
    <template #upstream="{ row }">
      <div class="cell-stack">
        <code>{{ row.upstreamUrl }}</code>
        <span
          v-if="(row.extraUpstreams?.length ?? 0) > 0 || (row.routes?.length ?? 0) > 0"
          class="cell-sub"
        >
          <template v-if="row.extraUpstreams?.length">
            {{
              t("upstreamNodes", {
                count: row.extraUpstreams.length + 1,
                policy: row.loadBalancingPolicy ?? "round_robin",
              })
            }}
          </template>
          <template v-if="row.extraUpstreams?.length && row.routes?.length"> · </template>
          <template v-if="row.routes?.length">
            {{ t("subRouteCount", { count: row.routes.length }) }}
          </template>
        </span>
      </div>
    </template>
    <template #protocols="{ row }">
      <div class="badges wrap-badges">
        <span class="badge" :class="{ info: row.enableTls }">{{
          row.enableTls ? "TLS" : "HTTP"
        }}</span>
        <span v-if="row.enableHttp3 && row.enableTls" class="badge info">HTTP/3</span>
        <span v-if="row.forceHttps" class="badge info">{{ t("badgeForceHttps") }}</span>
        <span v-if="row.enableWebSocket" class="badge info">WS</span>
        <span v-if="row.disableBuffering" class="badge info">{{ t("badgeStreaming") }}</span>
        <span v-if="row.enableHsts && row.enableTls" class="badge info">HSTS</span>
        <span v-if="row.cors?.enabled" class="badge info">CORS</span>
        <span
          v-if="(row.allowCidrs?.length ?? 0) > 0 || (row.denyCidrs?.length ?? 0) > 0"
          class="badge warning"
        >
          {{ t("badgeIpPolicy") }}
        </span>
      </div>
    </template>
    <template #status="{ row }">
      <span class="badge" :class="{ success: row.enabled }">{{
        row.enabled ? t("statusEnabled") : t("statusDisabled")
      }}</span>
    </template>
    <template #actions="{ row }">
      <div class="table-row-actions">
        <button
          v-if="canManage"
          type="button"
          class="table-row-action"
          :disabled="busy"
          @click="emit('open', { kind: 'site', site: row })"
        >
          {{ t("edit") }}
        </button>
        <button
          v-if="canManage"
          type="button"
          class="table-row-action"
          :disabled="busy"
          @click="emit('open', { kind: 'toggle', target: row })"
        >
          {{ row.enabled ? t("disable") : t("enable") }}
        </button>
        <button
          type="button"
          class="table-row-action"
          :disabled="busy"
          @click="emit('preview', row)"
        >
          {{ t("previewSiteConfig") }}
        </button>
        <button
          v-if="canManage"
          type="button"
          class="table-row-action"
          data-danger="true"
          :disabled="busy"
          @click="emit('open', { kind: 'deleteSite', target: row })"
        >
          {{ t("delete") }}
        </button>
      </div>
    </template>
  </Grid>
</template>
