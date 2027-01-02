<script setup lang="ts">
import { AppIcon } from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import type { StoreCatalogPackageDto } from "../api";
import { catalogIconUrl } from "../packageIcons";

const props = defineProps<{ pkg: StoreCatalogPackageDto }>();
const url = computed(() => catalogIconUrl(props.pkg));
const failed = ref(false);

watch(
  () => props.pkg,
  () => {
    failed.value = false;
  },
);
</script>

<template>
  <img
    v-if="url && !failed"
    :key="url"
    :src="url"
    class="mistyberry-app-icon mistyberry-app-icon--img"
    alt=""
    draggable="false"
    loading="lazy"
    width="30"
    height="30"
    @error="failed = true"
  />
  <AppIcon v-else :app-id="pkg.appId" :name="pkg.icon" :size="30" />
</template>
