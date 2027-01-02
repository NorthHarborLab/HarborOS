<script setup lang="ts">
import type { DesktopDevPendingApproval } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref } from "vue";
import { memberIdentity } from "../helpers/nativeTeam";

const props = defineProps<{ request: DesktopDevPendingApproval; busy: boolean }>();
const emit = defineEmits<{ cancel: []; confirm: [id: string] }>();
const member = computed(() => memberIdentity(props.request));
const confirmed = ref(false);
const initialId = props.request.approvalId;
function approve() {
  if (!props.busy && confirmed.value && member.value && props.request.approvalId === initialId)
    emit("confirm", initialId);
}
</script>

<template>
  <FormModal
    :open="true"
    title="核对成员申请"
    :busy="busy"
    :confirm-disabled="!confirmed || !member"
    confirm-text="仅批准这一项"
    @confirm="approve"
    @cancel="emit('cancel')"
    @reset="confirmed = false"
  >
    <div class="dw-single-form-stack member" data-testid="member-approval">
      <p class="dw-modal-lead">
        Codex 成员 <strong class="dw-mono">{{ member }}</strong> ·
        {{ request.kind === "member-command" ? "命令执行" : "文件写入" }}
      </p>
      <template v-if="request.command"
        ><strong>命令</strong>
        <pre class="dw-mono">{{ request.command }}</pre>
      </template>
      <p v-if="request.kind === 'member-fileChange'">
        本次审批可能允许修改文件。此请求未附可核对的完整差异，无法确认变更范围时请取消并拒绝。
      </p>
      <template v-if="request.cwd"
        ><strong>{{ request.kind === "member-command" ? "工作目录" : "请求写入范围" }}</strong>
        <pre class="dw-mono">{{ request.cwd }}</pre>
      </template>
      <template v-if="request.description"
        ><strong>申请原因</strong>
        <pre>{{ request.description }}</pre>
      </template>
      <label class="check"
        ><input
          v-model="confirmed"
          type="checkbox"
          :disabled="busy"
        />我已核对成员和操作，仅授权本次请求</label
      >
      <p>同一轮的其他申请需要逐项处理。取消后本次请求仍会等待裁决，直到撤回或超时。</p>
    </div>
  </FormModal>
</template>

<style scoped>
.member {
  min-width: 0;
  overflow-wrap: anywhere;
  color: var(--text);
}
.member p,
.member pre {
  margin: 0;
}
.member pre {
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  padding: 10px;
  border-radius: 6px;
}
.check {
  display: flex;
  align-items: center;
  gap: 8px;
}
.check input {
  flex: none;
  width: 18px;
  height: 18px;
}
</style>
