<script setup lang="ts">
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, reactive, ref, watch } from "vue";
import { client } from "../../api";
import { operationMessage } from "../../operationMessages";
import type { ChmodMatrixState, DesktopSftpEntry } from "../definitions/types";
import {
  chmodMatrixToOctal,
  formatSymbolicFromMatrix,
  normalizeOctalPermissions,
  octalToChmodMatrix,
} from "../helpers";

const feedback = useAppFeedback(client);

const props = defineProps<{
  open: boolean;
  entry: DesktopSftpEntry | null;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [payload: { path: string; permissionsOctal: string }];
}>();

const octalDraft = ref("0644");
const validationError = ref("");

const matrix = reactive<ChmodMatrixState>({
  specialDigit: 0,
  owner: { read: true, write: true, execute: false },
  group: { read: true, write: false, execute: false },
  other: { read: true, write: false, execute: false },
});

function applyOctalToMatrix(raw: string): boolean {
  const parsed = octalToChmodMatrix(raw);
  if (!parsed) return false;
  matrix.specialDigit = parsed.specialDigit;
  matrix.owner = { ...parsed.owner };
  matrix.group = { ...parsed.group };
  matrix.other = { ...parsed.other };
  return true;
}

function syncSnapshot(): void {
  const initial = normalizeOctalPermissions(props.entry?.permissionsOctal ?? "0644") ?? "0644";
  octalDraft.value = initial;
  applyOctalToMatrix(initial);
  validationError.value = "";
}

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      syncSnapshot();
    }
  },
);

function syncMatrixToOctal(): void {
  octalDraft.value = chmodMatrixToOctal(matrix);
  validationError.value = "";
}

function handleOctalInput(): void {
  const normalized = normalizeOctalPermissions(octalDraft.value);
  if (normalized) {
    applyOctalToMatrix(normalized);
    validationError.value = "";
  }
}

const symbolicPreview = computed(() => formatSymbolicFromMatrix(matrix));

function handleConfirm(): void {
  if (!props.entry) return;
  const normalized = normalizeOctalPermissions(octalDraft.value);
  if (!normalized) {
    const message = operationMessage("chmodValidationInvalid");
    validationError.value = message;
    void feedback.tip.warning(message);
    return;
  }
  validationError.value = "";
  emit("submit", {
    path: props.entry.fullPath,
    permissionsOctal: normalized,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    title="修改远程 POSIX 权限 (chmod)"
    :busy="busy"
    :maximizable="false"
    :show-reset="true"
    confirm-text="应用权限"
    @cancel="emit('cancel')"
    @reset="syncSnapshot"
    @confirm="handleConfirm"
  >
    <form v-if="entry" class="rf-modal-form" @submit.prevent="handleConfirm">
      <div class="rf-field">
        <span class="rf-field-label">目标远程路径</span>
        <code class="rf-path-code rf-mono">{{ entry.fullPath }}</code>
      </div>

      <div class="rf-chmod-grid">
        <div class="rf-chmod-card">
          <strong class="rf-chmod-role">属主 (Owner)</strong>
          <label class="square-switch-row">
            <input
              v-model="matrix.owner.read"
              class="square-switch-input"
              type="checkbox"
              :disabled="busy"
              @change="syncMatrixToOctal"
            />
            <strong>读取 (r)</strong>
          </label>
          <label class="square-switch-row">
            <input
              v-model="matrix.owner.write"
              class="square-switch-input"
              type="checkbox"
              :disabled="busy"
              @change="syncMatrixToOctal"
            />
            <strong>写入 (w)</strong>
          </label>
          <label class="square-switch-row">
            <input
              v-model="matrix.owner.execute"
              class="square-switch-input"
              type="checkbox"
              :disabled="busy"
              @change="syncMatrixToOctal"
            />
            <strong>执行 (x)</strong>
          </label>
        </div>

        <div class="rf-chmod-card">
          <strong class="rf-chmod-role">属组 (Group)</strong>
          <label class="square-switch-row">
            <input
              v-model="matrix.group.read"
              class="square-switch-input"
              type="checkbox"
              :disabled="busy"
              @change="syncMatrixToOctal"
            />
            <strong>读取 (r)</strong>
          </label>
          <label class="square-switch-row">
            <input
              v-model="matrix.group.write"
              class="square-switch-input"
              type="checkbox"
              :disabled="busy"
              @change="syncMatrixToOctal"
            />
            <strong>写入 (w)</strong>
          </label>
          <label class="square-switch-row">
            <input
              v-model="matrix.group.execute"
              class="square-switch-input"
              type="checkbox"
              :disabled="busy"
              @change="syncMatrixToOctal"
            />
            <strong>执行 (x)</strong>
          </label>
        </div>

        <div class="rf-chmod-card">
          <strong class="rf-chmod-role">其他 (Other)</strong>
          <label class="square-switch-row">
            <input
              v-model="matrix.other.read"
              class="square-switch-input"
              type="checkbox"
              :disabled="busy"
              @change="syncMatrixToOctal"
            />
            <strong>读取 (r)</strong>
          </label>
          <label class="square-switch-row">
            <input
              v-model="matrix.other.write"
              class="square-switch-input"
              type="checkbox"
              :disabled="busy"
              @change="syncMatrixToOctal"
            />
            <strong>写入 (w)</strong>
          </label>
          <label class="square-switch-row">
            <input
              v-model="matrix.other.execute"
              class="square-switch-input"
              type="checkbox"
              :disabled="busy"
              @change="syncMatrixToOctal"
            />
            <strong>执行 (x)</strong>
          </label>
        </div>
        <div class="rf-chmod-card">
          <label class="rf-chmod-role" for="rf-chmod-octal">八进制权限码</label>
          <input
            id="rf-chmod-octal"
            v-model="octalDraft"
            class="rf-input rf-mono rf-num rf-chmod-octal-input"
            type="text"
            name="permissionsOctal"
            maxlength="4"
            placeholder="0755"
            :disabled="busy"
            @input="handleOctalInput"
          />
          <span class="rf-pill" data-tone="info">
            符号预览：<code class="rf-mono">{{ symbolicPreview }}</code>
          </span>
        </div>
      </div>

      <p v-if="validationError" class="rf-field-error">{{ validationError }}</p>
    </form>
  </FormModal>
</template>
