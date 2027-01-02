<script setup lang="ts">
import {
  Activity,
  Archive,
  BadgeCheck,
  BadgeDollarSign,
  BadgePlus,
  Box,
  BookOpenText,
  Bot,
  BrainCircuit,
  Calculator,
  CalendarDays,
  ChartNoAxesCombined,
  CircleUserRound,
  Clapperboard,
  ClipboardCheck,
  CreditCard,
  Database,
  FlaskConical,
  FolderTree,
  HardDrive,
  History,
  Images,
  KeyRound,
  Landmark,
  LaptopMinimalCheck,
  LayoutGrid,
  ListRestart,
  ListTodo,
  ListVideo,
  LockKeyhole,
  Mail,
  MailCheck,
  Megaphone,
  MessagesSquare,
  MonitorCog,
  Network,
  Package,
  Radio,
  RadioTower,
  RefreshCw,
  Send,
  ServerCog,
  Settings,
  Shield,
  ShieldBan,
  ShieldCheck,
  SlidersHorizontal,
  UserRound,
  UserRoundSearch,
  Users,
  Waypoints,
  Webhook,
  Workflow,
} from "lucide-vue-next";
import { computed, shallowRef, watch } from "vue";
import type { Component } from "vue";
import { mistyberryIconComponents, resolveMistyBerryIconId } from "./appIcons";
import { resolveMenuIcon } from "./menuIcons";
const props = defineProps<{
  name: string;
  size?: number;
  appId?: string;
  src?: string;
  frameless?: boolean;
}>();
const imageFailed = shallowRef(false);
watch(
  () => props.src,
  () => {
    imageFailed.value = false;
  },
);
const useImage = computed(() => Boolean(props.src && !imageFailed.value));
const mistyberryIconId = computed(() =>
  useImage.value ? undefined : resolveMistyBerryIconId(props.name, props.appId),
);
const mistyberryComponent = computed(() =>
  mistyberryIconId.value ? mistyberryIconComponents[mistyberryIconId.value] : undefined,
);
const icons = {
  Activity,
  Archive,
  BadgeCheck,
  BadgeDollarSign,
  BadgePlus,
  Box,
  BookOpenText,
  Bot,
  BrainCircuit,
  Calculator,
  CalendarDays,
  ChartNoAxesCombined,
  CircleUserRound,
  Clapperboard,
  ClipboardCheck,
  CreditCard,
  Database,
  FlaskConical,
  FolderTree,
  HardDrive,
  History,
  Images,
  KeyRound,
  Landmark,
  LaptopMinimalCheck,
  LayoutGrid,
  ListRestart,
  ListTodo,
  ListVideo,
  LockKeyhole,
  Mail,
  MailCheck,
  Megaphone,
  MessagesSquare,
  MonitorCog,
  Network,
  Package,
  Radio,
  RadioTower,
  RefreshCw,
  Send,
  ServerCog,
  Settings,
  Shield,
  ShieldBan,
  ShieldCheck,
  SlidersHorizontal,
  UserRound,
  UserRoundSearch,
  Users,
  Waypoints,
  Webhook,
  Workflow,
};
const loaded = shallowRef<Component>();
let request = 0;
watch(
  [() => props.name, () => props.appId, useImage],
  async ([name, appId, isImg]) => {
    const expected = ++request;
    loaded.value = undefined;
    if (isImg || resolveMistyBerryIconId(name, appId) || icons[name as keyof typeof icons]) return;
    try {
      const icon = await resolveMenuIcon(name);
      if (request === expected) loaded.value = icon;
    } catch {
      // Keep a local fallback if this optional presentation chunk cannot be loaded.
    }
  },
  { immediate: true },
);
const component = computed(() => icons[props.name as keyof typeof icons] ?? loaded.value ?? Box);
</script>
<template>
  <img
    v-if="useImage"
    :src="src"
    :width="size ?? 22"
    :height="size ?? 22"
    class="mistyberry-app-icon mistyberry-app-icon--img"
    alt=""
    aria-hidden="true"
    draggable="false"
    @error="imageFailed = true"
  />
  <component
    :is="mistyberryComponent"
    v-else-if="mistyberryComponent"
    :size="size ?? 22"
    :frameless="frameless"
  />
  <component :is="component" v-else :size="size ?? 22" :stroke-width="1.7" aria-hidden="true" />
</template>
