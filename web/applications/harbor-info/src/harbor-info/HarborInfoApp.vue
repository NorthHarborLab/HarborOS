<script setup lang="ts">
import FeedbackToast from "@harbor/desktop-sdk/ui/FeedbackToast.vue";
import InfoSidebar from "./components/InfoSidebar.vue";
import SecurityEditor from "./components/SecurityEditor.vue";
import SecurityPolicyPane from "./components/SecurityPolicyPane.vue";
import ServiceStatusPane from "./components/ServiceStatusPane.vue";
import { useHarborInfo } from "./useHarborInfo";

const {
  activeTab,
  selectTab,
  ready,
  aggregated,
  checkedAt,
  loadingStatus,
  actions,
  security,
  refreshStatus,
  refreshSecurity,
  busy,
  editorOpen,
  openSecurityEditor,
  editableFields,
  securityDraft,
  resetSecurityEditor,
  closeSecurityEditor,
  saveSecurity,
  saving,
  dirty,
  toast,
} = useHarborInfo();
const { notice, dismiss } = toast;
</script>

<template>
  <main class="harbor-info" data-testid="harbor-info">
    <InfoSidebar :active-tab="activeTab" :aggregated="aggregated" @select="selectTab" />
    <div class="info-content">
      <ServiceStatusPane
        v-if="activeTab === 'status'"
        :aggregated="aggregated"
        :checked-at="checkedAt"
        :loading="loadingStatus"
        @refresh="refreshStatus"
      />
      <SecurityPolicyPane
        v-else
        :actions="actions"
        :ready="ready"
        :busy="busy"
        :security="security"
        @refresh="refreshSecurity"
        @edit="openSecurityEditor"
      />
    </div>
    <SecurityEditor
      v-model="securityDraft"
      :open="editorOpen"
      :busy="saving"
      :dirty="dirty"
      :editable-fields="editableFields"
      @cancel="closeSecurityEditor"
      @reset="resetSecurityEditor"
      @submit="saveSecurity"
    >
      <FeedbackToast v-if="editorOpen" :notice="notice" @dismiss="dismiss" />
    </SecurityEditor>
    <FeedbackToast v-if="!editorOpen" :notice="notice" @dismiss="dismiss" />
  </main>
</template>
