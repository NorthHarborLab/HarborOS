<script setup lang="ts">
import { Bell, MessageSquare, Monitor, ShieldCheck, UserRound } from "lucide-vue-next";
export type ProfileSection = "policy" | "devices" | "profile" | "security" | "sessions";
defineProps<{
  section: ProfileSection;
  avatarUrl: string;
  displayName: string;
  username: string;
}>();
const emit = defineEmits<{ select: [section: ProfileSection] }>();
const sections = [
  { key: "profile", name: "个人资料", icon: UserRound },
  { key: "policy", name: "通知策略", icon: Bell },
  { key: "security", name: "账号安全", icon: ShieldCheck },
  { key: "sessions", name: "我的会话", icon: MessageSquare },
  { key: "devices", name: "受信任设备", icon: Monitor },
] as const;
</script>
<template>
  <aside class="profile-sidebar">
    <div class="profile-identity">
      <img v-if="avatarUrl" class="profile-avatar image" :src="avatarUrl" alt="个人头像" />
      <span v-else class="avatar-fallback" aria-hidden="true"><UserRound :size="40" /></span>
      <h2>{{ displayName || "个人账号" }}</h2>
      <p v-if="username">@{{ username }}</p>
    </div>
    <nav class="profile-nav" aria-label="个人中心分区">
      <button
        v-for="item in sections"
        :key="item.key"
        type="button"
        :class="{ active: section === item.key }"
        :aria-current="section === item.key ? 'page' : undefined"
        @click="emit('select', item.key)"
      >
        <component :is="item.icon" :size="16" /><span>{{ item.name }}</span>
      </button>
    </nav>
  </aside>
</template>
