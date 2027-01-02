<script setup lang="ts">
import { EmptyState, createTranslator, useMistyBerryDesktop } from "@mistyberry/desktop-sdk";
import HostLadderApp from "./host-ladder/HostLadderApp.vue";

const t = createTranslator({
  connectFailed: {
    "zh-CN": "连接桌面宿主失败",
    "en-US": "Failed to connect to desktop host",
  },
});

const { client, context, error } = useMistyBerryDesktop();
</script>

<template>
  <HostLadderApp v-if="context" :client="client" />
  <EmptyState
    v-else-if="error"
    icon="lucide:network"
    :title="t('connectFailed')"
    :description="error.message"
  />
</template>
