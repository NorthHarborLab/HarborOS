<script setup lang="ts">
import {
  KeyRound,
  LockKeyhole,
  PanelLeftClose,
  PanelLeftOpen,
  ServerCog,
  ShieldAlert,
  ShieldCheck,
  Terminal,
  Usb,
} from "lucide-vue-next";

export type VaultSection = "personal" | "service" | "ssh" | "protection";

defineProps<{
  activeSection: VaultSection;
  collapsed: boolean;
  protectionLabel: string;
  protectionTitle: string;
  protectionTone: "success" | "warning" | "danger";
  protectionIcon: "tpm" | "usb" | "password" | "alert";
}>();

const emit = defineEmits<{
  select: [section: VaultSection];
  toggleCollapse: [];
}>();

const navItems: ReadonlyArray<{
  id: VaultSection;
  label: string;
  icon: typeof KeyRound;
}> = [
  { id: "personal", label: "个人密钥", icon: KeyRound },
  { id: "service", label: "服务密钥", icon: ServerCog },
  { id: "ssh", label: "SSH CA 授权", icon: Terminal },
  { id: "protection", label: "保护与恢复", icon: ShieldCheck },
];
</script>

<template>
  <aside class="secret-nav-rail" :class="{ collapsed }" aria-label="密钥库导航栏">
    <nav class="secret-nav-list" role="tablist" aria-orientation="vertical" aria-label="密钥库视图">
      <button
        v-for="item in navItems"
        :key="item.id"
        type="button"
        role="tab"
        class="secret-nav-item"
        :class="{ active: activeSection === item.id }"
        :aria-selected="activeSection === item.id"
        :aria-description="item.label"
        :data-testid="`secret-nav-${item.id}`"
        @click="emit('select', item.id)"
      >
        <span class="secret-nav-indicator" aria-hidden="true" />
        <component :is="item.icon" :size="16" aria-hidden="true" />
        <span v-if="!collapsed" class="secret-nav-label">{{ item.label }}</span>
      </button>
    </nav>

    <div class="secret-nav-footer">
      <button
        type="button"
        class="secret-status-row"
        :data-tone="protectionTone"
        :aria-label="protectionTitle"
        @click="emit('select', 'protection')"
      >
        <ShieldCheck v-if="protectionIcon === 'tpm'" :size="14" aria-hidden="true" />
        <Usb v-else-if="protectionIcon === 'usb'" :size="14" aria-hidden="true" />
        <LockKeyhole v-else-if="protectionIcon === 'password'" :size="14" aria-hidden="true" />
        <ShieldAlert v-else :size="14" aria-hidden="true" />
        <span v-if="!collapsed" class="secret-status-label">{{ protectionLabel }}</span>
      </button>

      <button
        type="button"
        class="secret-rail-toggle"
        :aria-label="collapsed ? '展开左侧导航栏' : '收起左侧导航栏'"
        :aria-expanded="!collapsed"
        @click="emit('toggleCollapse')"
      >
        <PanelLeftOpen v-if="collapsed" :size="16" aria-hidden="true" />
        <PanelLeftClose v-else :size="16" aria-hidden="true" />
        <span v-if="!collapsed">收起导航</span>
      </button>
    </div>
  </aside>
</template>
