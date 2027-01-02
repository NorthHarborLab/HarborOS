<script setup lang="ts">
import { useLibrary } from "./library";
import { daysUntil, type ShareOptions } from "./sharing";

defineProps<{ dynamic?: boolean; count?: number }>();
const model = defineModel<ShareOptions>({ required: true });
const lib = useLibrary();
const t = lib.t;
</script>
<template>
  <div class="share-options">
    <p v-if="dynamic">
      {{
        t(
          "同步共享现有授权目录中的相册成员，最多 25,000 项。移出后停止访问。新增或重新授权的目录需要撤回再发布。",
          "Shares up to 25,000 items from existing folders. Removed items lose access. Revoke and publish again to include new or reauthorized folders.",
        )
      }}
    </p>
    <p v-else-if="count">
      {{ count }}{{ t(" 项仅共享当前版本。", " items · current versions only.") }}
    </p>
    <label
      >{{ t("接收人角色", "Recipient role") }}
      <select v-model="model.role">
        <option value="viewer">{{ t("可查看", "Viewer") }}</option>
        <option value="commenter">{{ t("可查看和评论", "Commenter") }}</option>
      </select>
    </label>
    <label
      >{{ t("原件权限", "Originals") }}
      <select v-model="model.download">
        <option :value="false">{{ t("仅去位置信息预览", "Location-free previews only") }}</option>
        <option :value="true">{{ t("允许查看与下载原件", "Allow original downloads") }}</option>
      </select>
    </label>
    <label
      >{{ t("有效期", "Access expires") }}
      <select
        :value="model.expires ? 'fixed' : '0'"
        @change="model.expires = daysUntil(Number(($event.target as HTMLSelectElement).value))"
      >
        <option value="0">{{ t("随目录授权失效", "When folder access ends") }}</option>
        <option v-if="model.expires" value="fixed" disabled>
          {{ new Date(model.expires).toLocaleString(t("zh-CN", "en-US"), { timeZone: lib.zone }) }}
        </option>
        <option v-for="days in [1, 7, 30, 90]" :key="days" :value="days">
          {{ days }}{{ t(" 天后", " days from now") }}
        </option>
      </select>
    </label>
    <small>{{
      model.download
        ? t(
            "原件可能含 GPS。已保存的副本无法收回。",
            "Originals may contain GPS data. Saved copies cannot be revoked.",
          )
        : t(
            "仅交付重新编码的图片或视频封面。预览仍可保存。",
            "Only re-encoded photos and video posters are delivered. Previews can still be saved.",
          )
    }}</small>
  </div>
</template>
<style scoped>
.share-options {
  display: grid;
  gap: 12px;
}
label {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr);
  gap: 15px;
}
select {
  width: 100%;
  min-width: 0;
}
</style>
