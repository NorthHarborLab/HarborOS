<script setup lang="ts">
import { computed } from "vue";
import {
  Activity,
  AppWindow,
  Archive,
  Bell,
  Bot,
  Box,
  Clock,
  Code2,
  Database,
  FileText,
  FolderOpen,
  Gauge,
  Globe,
  HardDrive,
  KeyRound,
  Mail,
  Network,
  Package,
  ScrollText,
  Server,
  Shield,
  ShieldCheck,
  Sparkles,
  Terminal,
  Users,
} from "lucide-vue-next";

const props = withDefaults(defineProps<{ name: string; size?: number }>(), {
  size: 24,
});

const iconMap = {
  mail: Mail,
  gauge: Gauge,
  "harbor:app-store": Package,
  "harbor:user-management": Users,
  "harbor:secret-management": KeyRound,
  "harbor:system-audit": ShieldCheck,
  "harbor:task-management": Clock,
  "harbor:notification-channels": Bell,
  "harbor:ai-settings": Sparkles,
  "harbor:ai-playground": Bot,
  "harbor:ai-invocations": Gauge,
  "harbor:local-files": FolderOpen,
  "harbor:object-storage": Database,
  "harbor:host-monitor": Activity,
  "harbor:host-disks": HardDrive,
  "harbor:host-services": Server,
  "harbor:host-packages": Package,
  "harbor:host-logs": ScrollText,
  "harbor:host-terminal": Terminal,
  "harbor:host-firewall": Shield,
  "harbor:host-ports": Network,
  "harbor:host-gateway": Globe,
  "harbor:host-backup": Archive,
  "harbor:code-studio": Code2,
  "harbor:docker": Box,
  "harbor:db": Database,
  "lucide:file-text": FileText,
} as const;

const iconComponent = computed(() => {
  const key = props.name.trim().toLowerCase() as keyof typeof iconMap;
  return iconMap[key] ?? AppWindow;
});
</script>

<template>
  <span
    class="store-app-icon"
    :style="{ width: `${props.size}px`, height: `${props.size}px` }"
    aria-hidden="true"
  >
    <component :is="iconComponent" :size="Math.round(props.size * 0.72)" :stroke-width="1.8" />
  </span>
</template>

<style scoped>
.store-app-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
  border-radius: 7px;
  background: color-mix(in srgb, var(--accent) 14%, var(--surface-subtle));
  color: var(--accent);
}
</style>
