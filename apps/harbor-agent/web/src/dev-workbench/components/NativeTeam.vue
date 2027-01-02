<script setup lang="ts">
import { computed, ref } from "vue";
import { UsersRound } from "lucide-vue-next";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { CoalescedSessionBlock } from "../definitions/types";
import { nativeTeam } from "../helpers/nativeTeam";
const props = defineProps<{ blocks: CoalescedSessionBlock[]; engine: string }>();
const emit = defineEmits<{ locate: [sequence: number] }>();
const open = ref(false);
const team = computed(() => nativeTeam(props.blocks, props.engine));
function locate(sequence: number) {
  open.value = false;
  emit("locate", sequence);
}
</script>

<template>
  <div v-if="team.activities.length" class="team">
    <button class="button" type="button" data-testid="native-team" @click="open = true">
      <UsersRound :size="14" />
      <span class="dw-truncate"
        >{{ engine === "agy" ? "Swarm 请求记录" : "Codex 协作 · " + team.members.length + " 位成员"
        }}{{ team.partial ? " · 部分" : "" }}</span
      >
    </button>
    <FormModal
      v-if="open"
      :open="true"
      :title="engine === 'agy' ? 'Antigravity 原生 Swarm' : 'Codex 原生成员'"
      :show-reset="false"
      confirm-text="定位最近活动"
      @confirm="locate(team.activities[0]!.sequence)"
      @cancel="open = false"
    >
      <div class="dw-single-form-stack" data-testid="team-report">
        <p v-if="engine === 'agy'" class="dw-modal-lead">
          仅列出 /swarm
          请求及对应轮次的工具记录。工具记录不能证明成员已经创建。当前接口没有提供可核实的成员清单。
        </p>
        <template v-else>
          <p class="dw-modal-lead">
            以下是本会话最近收到的成员报告。操作完成不代表成员完成。代号只用于识别，无法打开子会话。这里不能批准或控制成员。
          </p>
          <strong>成员最近状态</strong>
          <p v-if="!team.members.length">本次操作尚未报告成员。</p>
          <div v-for="member in team.members" :key="member.alias" class="row">
            <span class="dw-mono">{{ member.alias }}</span>
            <span>{{ member.status }}</span>
            <button type="button" class="button" @click="locate(member.sequence)">
              定位 #{{ member.sequence }}
            </button>
          </div>
        </template>
        <p v-if="team.partial" role="status">只显示部分记录，最多 128 位成员、最近 64 条活动。</p>
        <strong>原生活动</strong>
        <div v-for="item in team.activities" :key="item.sequence" class="row">
          <span>{{ item.action }}</span>
          <span>{{ item.status }}</span>
          <button type="button" class="button" @click="locate(item.sequence)">
            定位 #{{ item.sequence }}
          </button>
        </div>
      </div>
    </FormModal>
  </div>
</template>
<style scoped>
.team {
  display: flex;
  flex: 0 0 auto;
  min-width: 0;
  padding: 4px 10px;
  border-bottom: 1px solid var(--border);
}
.team > button {
  max-width: 100%;
  min-width: 0;
}
.row {
  display: flex;
  gap: 12px;
  align-items: center;
  flex-wrap: wrap;
  padding: 6px 0;
  border-bottom: 1px solid var(--border);
  overflow-wrap: anywhere;
}
.row > button {
  margin-left: auto;
}
</style>
