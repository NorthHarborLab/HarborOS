<script setup lang="ts">
import { Pencil, RefreshCw } from "lucide-vue-next";
import { securityBooleanFields, securityFields } from "../definitions/constants";
import type { SecurityActions, SecuritySettings } from "../definitions/types";

defineProps<{
  ready: boolean;
  actions: SecurityActions;
  busy: boolean;
  security?: SecuritySettings;
}>();
defineEmits<{ refresh: []; edit: [] }>();
</script>

<template>
  <section
    class="info-pane"
    id="panel-security"
    data-testid="panel-security"
    role="tabpanel"
    aria-labelledby="tab-security"
  >
    <header class="context-toolbar">
      <span class="toolbar-meta">宿主机 root 登录守卫、Sudo 提权策略、密码与会话安全全局配置</span>
      <button
        class="button secondary"
        type="button"
        data-testid="refresh-security-settings"
        :disabled="busy"
        @click="$emit('refresh')"
      >
        <RefreshCw :size="14" :stroke-width="1.75" aria-hidden="true" />刷新
      </button>
      <button
        v-if="actions.edit && security?.editableFields.length"
        class="button primary"
        type="button"
        data-testid="edit-security-settings"
        :disabled="busy"
        @click="$emit('edit')"
      >
        <Pencil :size="14" :stroke-width="1.75" aria-hidden="true" />编辑策略
      </button>
    </header>
    <div v-if="!ready" class="empty-state">正在连接桌面…</div>
    <div v-else-if="!actions.read && !busy" class="empty-state">没有安全策略查看权限</div>
    <div v-else-if="security" class="security-grid">
      <article v-for="field in securityFields" :key="field.key" class="security-card">
        <div class="security-card-head">
          <span>{{ field.label }}</span>
          <strong
            >{{ security[field.key]
            }}<template v-if="field.description"> {{ field.suffix }}</template></strong
          >
        </div>
        <small>{{ field.description ?? field.suffix }}</small>
      </article>
      <article v-for="toggle in securityBooleanFields" :key="toggle.key" class="security-card">
        <div class="security-card-head">
          <span>{{ toggle.label }}</span>
          <strong>{{ security[toggle.key] ? "已启用" : "未启用" }}</strong>
        </div>
        <small>{{ toggle.description }}</small>
      </article>
    </div>
    <div v-else class="empty-state">{{ busy ? "正在读取安全策略…" : "暂时无法读取安全策略" }}</div>
  </section>
</template>
