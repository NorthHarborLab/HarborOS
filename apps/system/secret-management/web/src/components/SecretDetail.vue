<script setup lang="ts">
import { CopyButton } from "@mistyberry/desktop-sdk";
import { X } from "lucide-vue-next";
import { computed } from "vue";
import { highlightJson } from "../definitions/jsonHighlight";
import type { SecretData } from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{ path: string; version: number; data: SecretData; canEdit: boolean }>();
const emit = defineEmits<{ close: []; edit: [] }>();
const formatted = computed(() => JSON.stringify(props.data, null, 2));
const tokens = computed(() => highlightJson(formatted.value));
</script>

<template>
  <aside class="secret-detail" :aria-label="t('detail.aria')">
    <header>
      <div>
        <strong>{{ path }}</strong>
        <span>{{ t("detail.version", { version }) }}</span>
      </div>
      <button
        type="button"
        :aria-label="t('detail.close')"
        :title="t('detail.close')"
        @click="emit('close')"
      >
        <X :size="18" />
      </button>
    </header>
    <pre
      data-testid="secret-json-viewer"
      :aria-label="t('detail.jsonAria')"
    ><code><span v-for="(token, index) in tokens" :key="index" :class="`json-${token.kind}`">{{ token.text }}</span></code></pre>
    <footer>
      <CopyButton :value="formatted" :label="t('common.copy')" :copied-label="t('common.copied')" />
      <button v-if="canEdit" class="button primary" type="button" @click="emit('edit')">
        {{ t("common.edit") }}
      </button>
    </footer>
  </aside>
</template>
