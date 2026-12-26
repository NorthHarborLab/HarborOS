<script setup lang="ts">
import { siteColumns } from "../definitions/columns";
import type { Site, Dialog } from "../definitions/types";
import { useGatewayGrid } from "../useGatewayGrid";

const props = defineProps<{ sites: Site[]; canManage: boolean; busy: boolean }>();
const emit = defineEmits<{ open: [dialog: Dialog]; preview: [site: Site] }>();
const Grid = useGatewayGrid<Site>("sites", siteColumns, () => props.sites);
</script>

<template>
  <Grid>
    <template #address="{ row }">
      <div class="cell-stack">
        <code>{{ row.domain }}:{{ row.listenPort }}</code>
        <span v-if="row.domainAliases?.length" class="cell-sub">
          +{{ row.domainAliases.length }} 个域名别名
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
            {{ row.extraUpstreams.length + 1 }} 节点 · {{ row.loadBalancingPolicy }}
          </template>
          <template v-if="row.extraUpstreams?.length && row.routes?.length"> · </template>
          <template v-if="row.routes?.length">{{ row.routes.length }} 条子路由</template>
        </span>
      </div>
    </template>
    <template #protocols="{ row }">
      <div class="badges wrap-badges">
        <span class="badge" :class="{ info: row.enableTls }">{{
          row.enableTls ? "TLS" : "HTTP"
        }}</span>
        <span v-if="row.enableHttp3 && row.enableTls" class="badge info">HTTP/3</span>
        <span v-if="row.forceHttps" class="badge info">强制 HTTPS</span>
        <span v-if="row.enableWebSocket" class="badge info">WS</span>
        <span v-if="row.disableBuffering" class="badge info">流式</span>
        <span v-if="row.enableHsts && row.enableTls" class="badge info">HSTS</span>
        <span v-if="row.cors?.enabled" class="badge info">CORS</span>
        <span
          v-if="(row.allowCidrs?.length ?? 0) > 0 || (row.denyCidrs?.length ?? 0) > 0"
          class="badge warning"
        >
          IP 策略
        </span>
      </div>
    </template>
    <template #status="{ row }">
      <span class="badge" :class="{ success: row.enabled }">{{
        row.enabled ? "已启用" : "已停用"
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
          编辑
        </button>
        <button
          v-if="canManage"
          type="button"
          class="table-row-action"
          :disabled="busy"
          @click="emit('open', { kind: 'toggle', target: row })"
        >
          {{ row.enabled ? "停用" : "启用" }}
        </button>
        <button
          type="button"
          class="table-row-action"
          :disabled="busy"
          @click="emit('preview', row)"
        >
          预览配置
        </button>
        <button
          v-if="canManage"
          type="button"
          class="table-row-action"
          data-danger="true"
          :disabled="busy"
          @click="emit('open', { kind: 'deleteSite', target: row })"
        >
          删除
        </button>
      </div>
    </template>
  </Grid>
</template>
