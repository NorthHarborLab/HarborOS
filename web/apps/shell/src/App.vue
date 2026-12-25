<script setup lang="ts">
import { onMounted, watch } from "vue";
import { useAuthStore } from "./features/auth/store";
import LoginScreen from "./features/auth/components/LoginScreen.vue";
import DesktopFeedbackHost from "./features/feedback/DesktopFeedbackHost.vue";
import { useDesktopFeedbackStore } from "./features/feedback/store";
const auth = useAuthStore();
const feedback = useDesktopFeedbackStore();
onMounted(() => {
  void auth.initialize();
});
watch(
  () => auth.authenticated,
  (authenticated) => {
    if (!authenticated) feedback.reset();
  },
);
</script>
<template>
  <RouterView v-if="auth.authenticated" />
  <LoginScreen v-else />
  <DesktopFeedbackHost />
</template>
