<script setup lang="ts">
import { useDesktopFormatters } from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import { t } from "../i18n";
import { desktopZones, type DesktopOptions } from "../types";

const props = defineProps<{ options: DesktopOptions; disabled: boolean }>();
const emit = defineEmits<{ apply: [settings: DesktopOptions] }>();
const format = useDesktopFormatters();
const draft = ref({ ...props.options });
const dirty = computed(() =>
  (Object.keys(draft.value) as (keyof DesktopOptions)[]).some(
    (key) => props.options[key] !== draft.value[key],
  ),
);
watch(
  () => props.options,
  (value) => {
    draft.value = { ...value };
  },
);
watch(
  () => draft.value.memoryMiB,
  (memory) => {
    if (draft.value.shmMiB > memory / 2) draft.value.shmMiB = memory / 2;
  },
);
</script>
<template>
  <fieldset class="desktop-limits" :disabled="disabled">
    <legend>{{ t("desktopTitle") }}</legend>
    <div class="desktop-limits__region">
      <label
        >{{ t("desktopLocale") }}
        <select v-model="draft.locale" class="fluent-select">
          <option value="zh-CN">{{ t("langZhCN") }}</option>
          <option value="zh-TW">{{ t("langZhTW") }}</option>
          <option value="en-US">{{ t("langEnUS") }}</option>
          <option value="en-GB">{{ t("langEnGB") }}</option>
        </select>
      </label>
      <label
        >{{ t("desktopZone") }}
        <select v-model="draft.timeZone" class="fluent-select">
          <option v-for="zone in desktopZones" :key="zone" :value="zone">{{ zone }}</option>
        </select>
      </label>
    </div>
    <div class="desktop-limits__resources">
      <label
        >{{ t("desktopCpu") }}
        <select v-model="draft.cpuMilli" class="fluent-select">
          <option v-for="v in [2000, 2500, 4000, 6000, 8000]" :key="v" :value="v">
            {{ format.formatNumber(v / 1000) }}
          </option>
        </select>
      </label>
      <label
        >{{ t("desktopMemory") }}
        <select v-model="draft.memoryMiB" class="fluent-select">
          <option v-for="v in [2048, 4096, 6144, 8192]" :key="v" :value="v">
            {{ v / 1024 }} GiB
          </option>
        </select>
      </label>
      <label
        >{{ t("desktopShm") }}
        <select v-model="draft.shmMiB" class="fluent-select">
          <option
            v-for="v in [512, 1024, 2048]"
            :key="v"
            :value="v"
            :disabled="v > draft.memoryMiB / 2"
          >
            {{ v }} MiB
          </option>
        </select>
      </label>
    </div>
    <small>{{ t("desktopHint") }}</small>
    <label class="store-option">
      <input type="checkbox" v-model="draft.webStore" /> {{ t("webStoreTitle") }}
    </label>
    <small v-if="draft.webStore">{{ t("webStoreHint") }}</small>
    <div v-if="dirty" class="image-actions">
      <button type="button" class="button primary" @click="emit('apply', { ...draft })">
        {{ t("applyDesktop") }}
      </button>
      <button type="button" class="button" @click="draft = { ...options }">
        {{ t("cancelBtn") }}
      </button>
    </div>
  </fieldset>
</template>
<style scoped>
.desktop-limits label.store-option {
  display: flex;
  align-items: center;
  gap: 7px;
}
.store-option input {
  width: 16px;
  height: 16px;
  margin: 0;
}
.desktop-limits {
  display: grid;
  gap: 10px;
  min-width: 0;
  margin: 6px 0;
  padding: 0;
  border: 0;
}
.desktop-limits legend {
  padding: 0 0 8px;
  font-size: 13px;
  font-weight: 600;
}
.desktop-limits__region,
.desktop-limits__resources {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 176px), 1fr));
  gap: 10px;
}
.desktop-limits__resources {
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 128px), 1fr));
}
.desktop-limits label {
  display: grid;
  gap: 4px;
  min-width: 0;
  font-size: 12px;
}
.desktop-limits select {
  width: 100%;
  min-width: 0;
}
</style>
