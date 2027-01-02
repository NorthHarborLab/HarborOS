<script setup lang="ts">
import type { DesktopHostDiskMountOptionFlags } from "@mistyberry/desktop-sdk";
const flags = defineModel<DesktopHostDiskMountOptionFlags>({ required: true });
</script>
<template>
  <div class="strip wide">
    <label class="tick"
      ><input v-model="flags.readOnly" name="readOnly" type="checkbox" />只读</label
    >
    <label class="tick"
      ><input v-model="flags.noExec" name="noExec" type="checkbox" />禁止执行</label
    >
    <label class="tick"
      ><input
        v-model="flags.noAtime"
        name="noAtime"
        type="checkbox"
        @change="flags.relAtime = false"
      />不记录访问时间</label
    >
  </div>
</template>
