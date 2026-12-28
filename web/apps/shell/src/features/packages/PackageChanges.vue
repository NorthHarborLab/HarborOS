<script setup lang="ts">
import { computed } from "vue";
import type { InstalledAppDto, StoreCatalogPackageDto } from "./api";
import { packageChanges } from "./catalog";
import type { CatalogTranslator } from "./catalogMessages";

const props = defineProps<{
  pkg: Pick<StoreCatalogPackageDto, "capabilities" | "aptDependencies">;
  app?: InstalledAppDto;
  t: CatalogTranslator;
}>();
const grants = defineModel<string[]>({ required: true });
const changes = computed(() => packageChanges(props.pkg, props.app));
</script>
<template>
  <div class="package-changes">
    <strong>{{ t("permissions") }}</strong>
    <span v-if="!pkg.capabilities.length && !changes.removed.length">{{ t("noPermissions") }}</span>
    <label v-for="cap in pkg.capabilities" :key="cap">
      <input v-model="grants" type="checkbox" :value="cap" />
      <code>{{ cap }}</code>
      <small v-if="changes.added.includes(cap)">{{ t("added") }}</small>
    </label>
    <span v-for="cap in changes.removed" :key="cap"
      >{{ t("removed") }} · <s>{{ cap }}</s></span
    >
    <strong>{{ t("dependencies") }}</strong>
    <span v-if="!changes.dependencies.length">{{ t("unchanged") }}</span>
    <span v-for="dep in changes.dependencies" :key="dep.name">
      <code>{{ dep.name }}</code>
      {{ dep.before ? dep.before.minVersion || t("anyVersion") : "—" }}
      →
      {{ dep.after ? dep.after.minVersion || t("anyVersion") : t("removed") }}
      <small v-if="dep.after && !dep.after.satisfied">{{ t("installDependency") }}</small>
    </span>
  </div>
</template>
<style scoped>
.package-changes {
  display: grid;
  gap: 6px;
  overflow-wrap: anywhere;
}
.package-changes strong {
  margin-top: 4px;
}
.package-changes label {
  display: flex;
  align-items: center;
  gap: 6px;
}
.package-changes input {
  width: auto;
  flex: none;
}
.package-changes small {
  color: var(--accent-text);
  margin-inline-start: 4px;
}
</style>
