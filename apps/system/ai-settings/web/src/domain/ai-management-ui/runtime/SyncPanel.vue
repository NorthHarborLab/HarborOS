<script setup lang="ts">
import { computed, ref } from "vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ArrowRightLeft, CircleCheck, FileText } from "lucide-vue-next";
import { t } from "./labels";
import { names, withdrawals, targets, type Snapshot, type Plan } from "./profile";

const props = defineProps<{ snapshot: Snapshot; plan?: Plan; editable: boolean; busy: boolean }>();
const emit = defineEmits<{ apply: [] }>();
const confirm = ref(false);
const removed = computed(() => (props.plan ? withdrawals(props.plan, props.snapshot) : []));
const summaries = computed(() =>
  targets.map((id) => {
    const { skills, mcp } = props.snapshot.profile;
    const definition = props.snapshot.engines.find((e) => e.id === id);
    return {
      id,
      definition,
      skills: skills.filter((row) => row.targets.includes(id)),
      mcp: mcp.filter((row) => row.targets.includes(id)),
    };
  }),
);
function apply() {
  confirm.value = false;
  emit("apply");
}
</script>
<template>
  <section class="runtime-group">
    <div class="runtime-platforms">
      <article v-for="item in summaries" :key="item.id" class="runtime-card">
        <div class="runtime-title">
          <strong>{{ names[item.id] }}</strong>
          <span class="muted">{{
            t("counts", { skills: item.skills.length, mcp: item.mcp.length })
          }}</span>
        </div>
        <div v-for="kind in ['skills', 'mcp'] as const" :key="kind" class="runtime-destination">
          <code>~/{{ item.definition?.[kind] }}</code>
          <span v-for="row in item[kind]" :key="row.name" class="protocol-badge">{{
            row.name
          }}</span>
        </div>
      </article>
    </div>
    <p class="muted">{{ t("writeNote") }}</p>
    <template v-if="plan">
      <div v-if="plan.resources?.length" class="runtime-card">
        <h3>{{ t("resourceState") }}</h3>
        <p class="muted">{{ t("grantsNote") }}</p>
        <div
          v-for="row in plan.resources"
          :key="[row.target, row.kind, row.name, row.file].join('/')"
          class="runtime-line runtime-change"
        >
          <span>{{ names[row.target] }} · {{ t(row.kind) }}</span>
          <code class="runtime-grow">{{ row.name }}{{ row.file ? "/" + row.file : "" }}</code>
          <span class="protocol-badge" :class="{ 'runtime-error': row.state === 'conflict' }">
            {{ t(row.state === "synced" ? "unchanged" : row.state) }}
          </span>
        </div>
      </div>
      <div v-if="removed.length" class="runtime-warning">
        <strong>{{ t("removeWarning") }}</strong>
        <div v-for="row in removed" :key="row.target + row.kind + row.name">
          {{ names[row.target] }} · {{ t(row.kind) }} · {{ row.name }}
        </div>
      </div>
      <p v-if="plan.blocked" class="runtime-warning" role="alert">{{ t("blockedSync") }}</p>
      <div v-else-if="plan.changes.length" class="runtime-group">
        <div class="runtime-line">
          <h3>{{ t("changeCount", { count: plan.changes.length }) }}</h3>
          <button
            class="button primary"
            type="button"
            :disabled="busy || !editable"
            @click="confirm = true"
          >
            <ArrowRightLeft :size="15" />{{ t("apply") }}
          </button>
        </div>
        <div class="runtime-card">
          <div
            v-for="change in plan.changes"
            :key="change.file"
            class="runtime-line runtime-change"
          >
            <FileText :size="15" /><code class="runtime-grow">{{ change.file }}</code>
            <span class="protocol-badge" :class="{ 'runtime-error': change.action === 'remove' }">{{
              t(change.action)
            }}</span>
          </div>
        </div>
        <p class="muted">{{ t("expiry") }}</p>
      </div>
      <div v-else class="runtime-line runtime-card">
        <CircleCheck :size="17" class="status-positive" /><strong class="runtime-grow">{{
          t("synced")
        }}</strong>
      </div>
      <FormModal
        :open="confirm"
        :title="t('confirmSync')"
        :confirm-text="t('apply')"
        :show-reset="false"
        :busy="busy"
        :maximizable="false"
        initial-focus="cancel"
        @cancel="confirm = false"
        @confirm="apply"
      >
        <div class="runtime-group">
          <strong>{{ t("changeCount", { count: plan.changes.length }) }}</strong>
          <p>{{ t("writeNote") }}</p>
          <div v-if="removed.length" class="runtime-warning">
            <strong>{{ t("removeWarning") }}</strong>
            <div v-for="row in removed" :key="row.target + row.kind + row.name">
              {{ names[row.target] }} · {{ t(row.kind) }} · {{ row.name }}
            </div>
          </div>
          <p v-if="snapshot.profile.mcp.some((item) => item.command)" class="runtime-warning">
            {{ t("reviewName") }}
          </p>
          <div v-for="item in snapshot.profile.mcp" :key="item.name" class="runtime-title">
            <strong>{{ item.name }}</strong>
            <code>{{
              item.url ||
              [item.command, ...(item.args ?? [])].map((part) => JSON.stringify(part)).join(" ")
            }}</code>
          </div>
        </div>
      </FormModal>
    </template>
  </section>
</template>
