<script setup lang="ts">
import { t as tr } from "../text";
import type {
  DesktopHostSmartDictionaryItem as Entry,
  DesktopHostSmartDictionaryQuery,
} from "@mistyberry/desktop-sdk";
import { ref, reactive } from "vue";
import { dictionaryPage, useWorkspace } from "../api";
import { useDiskGrid } from "../grid";
import { dictionaryColumns } from "../definitions/columns";
import ConfigModal from "./ConfigModal.vue";
const w = useWorkspace(),
  entry = ref<Entry>(),
  open = ref(false);
const filters = reactive({ protocol: "", category: "", keyword: "" });
let query: DesktopHostSmartDictionaryQuery = {};
const [Grid, grid] = useDiskGrid<Entry>(
  dictionaryColumns,
  () => w.revision,
  (page, pageSize) => dictionaryPage(w.api, { ...query, page, pageSize }),
  true,
);
function search() {
  query = {
    protocol: filters.protocol || undefined,
    category: filters.category || undefined,
    keyword: filters.keyword || undefined,
  };
  void grid.reload();
}
function edit(item?: Entry) {
  entry.value = item;
  open.value = true;
}
</script>
<template>
  <form class="strip" @submit.prevent="search">
    <input v-model.trim="filters.protocol" :aria-label="tr('协议')" :placeholder="tr('协议')" />
    <input v-model.trim="filters.category" :aria-label="tr('分类')" :placeholder="tr('分类')" />
    <input v-model.trim="filters.keyword" :aria-label="tr('关键词')" :placeholder="tr('关键词')" />
    <button class="button">{{ tr("查询") }}</button>
    <button
      v-if="w.topology?.permissions.canSettings"
      type="button"
      class="button primary"
      @click="edit()"
    >
      {{ tr("新增词条") }}
    </button>
  </form>
  <div class="fill">
    <Grid>
      <template #description="{ row }"
        ><span :title="row.chineseDescription">{{ row.chineseDescription }}</span></template
      >
      <template #source="{ row }">{{ row.isBuiltIn ? tr("预置") : tr("自定义") }}</template>
      <template #actions="{ row }"
        ><div v-if="w.topology?.permissions.canSettings" class="table-row-actions">
          <button class="table-row-action" @click="edit(row)">{{ tr("编辑") }}</button>
        </div></template
      >
    </Grid>
  </div>
  <ConfigModal
    v-if="open"
    mode="dictionary"
    :entry="entry"
    @saved="grid.query()"
    @close="open = false"
  />
</template>
