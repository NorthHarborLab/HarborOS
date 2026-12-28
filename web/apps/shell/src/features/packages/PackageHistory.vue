<script setup lang="ts">
import type { CatalogEntry } from "./catalog";
import type { CatalogTranslator } from "./catalogMessages";

defineProps<{ releases: CatalogEntry[]; t: CatalogTranslator; disabled: boolean }>();
const emit = defineEmits<{ review: [pkg: CatalogEntry] }>();
</script>
<template>
  <details v-if="releases.length" class="versions">
    <summary>{{ t("history") }} · {{ releases.length }}</summary>
    <div class="choices">
      <div
        v-for="pkg in releases"
        :key="[pkg.sourceId, pkg.publisherKeyId, pkg.version, pkg.sha256].join(':')"
      >
        <span>v{{ pkg.version }} · {{ pkg.sourceName }}</span>
        <span v-if="pkg.blocked">{{ t(pkg.blocked) }}</span>
        <span v-else-if="!pkg.signatureTrusted">{{ t("untrusted") }}</span>
        <button
          v-else-if="pkg.action"
          class="button"
          type="button"
          :disabled="disabled"
          @click="emit('review', pkg)"
        >
          {{ t(pkg.action) }}
        </button>
      </div>
    </div>
  </details>
</template>
<style scoped>
.versions {
  font-size: 12px;
}
.versions summary {
  color: var(--accent-text);
  cursor: pointer;
  width: fit-content;
}
.choices {
  max-height: 220px;
  overflow: auto;
  margin-block: 8px;
  padding-inline: 8px;
  background: var(--surface-muted);
  border-radius: 6px;
}
.choices > div {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;
  overflow-wrap: anywhere;
  padding-block: 6px;
}
.choices > div + div {
  border-top: 1px solid var(--border);
}
</style>
