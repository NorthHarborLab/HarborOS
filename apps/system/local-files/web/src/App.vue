<script setup lang="ts">
import LocalFilesApp from "./local-files/LocalFilesApp.vue";

const embedded = window.parent !== window;
</script>

<template>
  <LocalFilesApp v-if="embedded" />
  <p v-else>请从工作台桌面打开“MistyBerry File”。</p>
</template>
