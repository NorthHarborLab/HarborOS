<script setup lang="ts">
import { computed, ref, watch } from "vue";
import AppIcon from "@desktop/ui/AppIcon.vue";
import type { StoreCatalogPackageDto } from "./api";
import { catalogIconUrl, packageIconUrl } from "./packageIcons";

const props = defineProps<{ pkg: StoreCatalogPackageDto }>();
const url = computed(() => catalogIconUrl(props.pkg));
const failed = ref(false);
// A successful refresh may restore an icon at the same address.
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
  <AppIcon
    v-else
    :app-id="pkg.appId"
    :name="pkg.icon"
    :src="packageIconUrl(pkg.appId, pkg.icon)"
    :size="30"
  />
</template>
