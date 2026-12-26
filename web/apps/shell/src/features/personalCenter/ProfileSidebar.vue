<script setup lang="ts">
import { computed } from "vue";
import { Bell, MessageSquare, Monitor, ShieldCheck, UserRound } from "lucide-vue-next";
import type { SupportedLocale } from "../settings/types";
import type { ProfileSection } from "./definitions";

const props = defineProps<{
  section: ProfileSection;
  avatarUrl: string;
  displayName: string;
  username: string;
  locale: SupportedLocale;
}>();

const emit = defineEmits<{ select: [section: ProfileSection] }>();

const en = computed(() => props.locale === "en-US");
const sections = computed(() => [
  { key: "profile" as const, name: en.value ? "Profile" : "个人资料", icon: UserRound },
  { key: "policy" as const, name: en.value ? "Notifications" : "通知策略", icon: Bell },
  { key: "security" as const, name: en.value ? "Account Security" : "账号安全", icon: ShieldCheck },
  { key: "sessions" as const, name: en.value ? "My Sessions" : "我的会话", icon: MessageSquare },
  { key: "devices" as const, name: en.value ? "Trusted Devices" : "受信任设备", icon: Monitor },
]);
</script>

<template>
  <aside class="profile-sidebar">
    <div class="profile-identity">
      <img
        v-if="avatarUrl"
        class="profile-avatar image"
        :src="avatarUrl"
        :alt="en ? 'Personal avatar' : '个人头像'"
      />
      <span v-else class="avatar-fallback" aria-hidden="true">
        <UserRound :size="40" />
      </span>
      <h2>{{ displayName || (en ? "Personal Account" : "个人账号") }}</h2>
      <p v-if="username">@{{ username }}</p>
    </div>
    <nav class="profile-nav" :aria-label="en ? 'Personal center sections' : '个人中心分区'">
      <button
        v-for="item in sections"
        :key="item.key"
        type="button"
        :data-testid="`personal-center-nav-${item.key}`"
        :class="{ active: section === item.key }"
        :aria-current="section === item.key ? 'page' : undefined"
        @click="emit('select', item.key)"
      >
        <component :is="item.icon" :size="16" />
        <span>{{ item.name }}</span>
      </button>
    </nav>
  </aside>
</template>
