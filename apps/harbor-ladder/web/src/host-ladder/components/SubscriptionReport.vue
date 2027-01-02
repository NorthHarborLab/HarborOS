<script setup lang="ts">
import type { LadderSubscription } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
defineProps<{ subscription: LadderSubscription }>();
const emit = defineEmits<{ close: [] }>();
</script>

<template>
  <FormModal
    v-if="subscription.report"
    open
    title="订阅导入结果"
    :maximizable="false"
    :show-reset="false"
    confirm-text="知道了"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <section class="subscription-report">
      <strong>{{ subscription.name }}</strong>
      <p>
        已导入 {{ subscription.report.imported }} 个节点，跳过
        {{ subscription.report.skipped.length }} 个。变更已保存到草稿。
      </p>
      <ol aria-label="跳过的节点">
        <li v-for="item in subscription.report.skipped" :key="item.location">
          <strong>{{ item.name || "未命名节点" }}</strong>
          <small>{{ item.location }}</small>
          <div>{{ item.reason }}</div>
        </li>
      </ol>
    </section>
  </FormModal>
</template>

<style scoped>
.subscription-report p {
  margin: 4px 0 12px;
}
.subscription-report ol {
  list-style: none;
  padding: 0;
  margin: 0;
}
.subscription-report li {
  border-top: 1px solid var(--border);
  padding: 10px 0;
}
.subscription-report small {
  margin-inline-start: 10px;
  color: var(--text-muted);
}
.subscription-report li div {
  margin-top: 3px;
}
</style>
