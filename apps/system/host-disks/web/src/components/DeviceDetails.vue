<script setup lang="ts">
import { computed, onMounted, onBeforeUnmount, ref } from "vue";
import { X } from "lucide-vue-next";
import { bytes } from "../rules";
import { number, t } from "../text";
import type { Device } from "../definitions/types";
const { device } = defineProps<{ device: Device; managed: boolean }>();
defineEmits<{ close: [] }>();
const dialog = ref<HTMLDialogElement>(),
  filter = ref("");
const matches = (s: string) => s.toLowerCase().includes(filter.value.trim().toLowerCase());
const reasons = computed(() => [...new Set(device.protectionReasons)].filter(matches));
const mounts = computed(() => device.mounts.filter((m) => matches(m.mountPoint)));
onMounted(() => dialog.value?.showModal());
onBeforeUnmount(() => dialog.value?.close());
</script>
<template>
  <dialog ref="dialog" class="device-details" aria-labelledby="device-path" @close="$emit('close')">
    <header class="modal-title">
      <h2 id="device-path">{{ device.devicePath }}</h2>
      <button class="button" :aria-label="t('关闭')" @click="dialog?.close()">
        <X :size="16" />
      </button>
    </header>
    <div class="detail-tools">
      <div>
        {{ device.kind }} · {{ bytes(device.capacityBytes) }} · {{ device.fileSystemType || "—" }} ·
        {{ device.fileSystemUuid || "—" }}
      </div>
      <input
        v-if="device.protectionReasons.length || device.mounts.length > 1"
        v-model="filter"
        type="search"
        :placeholder="t('筛选路径或原因')"
        :aria-label="t('筛选路径或原因')"
      />
    </div>
    <div class="detail-scroll" tabindex="0">
      <p v-if="filter && !mounts.length && !reasons.length">{{ t("无匹配结果") }}</p>
      <section v-if="reasons.length">
        <h3>{{ t("保护与占用原因") }} ({{ number(reasons.length) }})</h3>
        <ul>
          <li v-for="reason in reasons" :key="reason">{{ reason }}</li>
        </ul>
      </section>
      <section v-if="mounts.length">
        <h3>{{ t("挂载点") }} ({{ number(mounts.length) }})</h3>
        <ul>
          <li v-for="m in mounts" :key="m.mountId">
            <code>{{ m.mountPoint }}</code> · {{ m.fileSystemType }}
            <span v-if="managed || m.isManagedFstab"> · fstab {{ t("托管") }}</span>
            <div>
              {{ t("已用容量") }} {{ bytes(m.usedBytes) }} ({{ number(m.usagePercent, 1) }}%) ·
              {{ t("剩余可用") }} {{ bytes(m.availableBytes) }}
            </div>
          </li>
        </ul>
      </section>
    </div>
  </dialog>
</template>
