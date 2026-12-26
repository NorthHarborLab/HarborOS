<script setup lang="ts">
import { MessageSquareCode, Plus } from "lucide-vue-next";
import { tAgent } from "../agentLocale";
import type { DesktopDevSession } from "../definitions/types";
import SessionLibrary from "./SessionLibrary.vue";
import type { SessionLibraryApi } from "../useSessionLibrary";
defineProps<{
  activeWorkspaceId: string | null;
  canExecuteSession: boolean;
  sessions: DesktopDevSession[];
  libraryApi: SessionLibraryApi;
  activeSessionId: string | null;
  sessionReadDenied: boolean;
}>();
const emit = defineEmits<{
  "select-session": [sessionId: string, sequence?: number];
  "session-changed": [row: DesktopDevSession];
  "reload-sessions": [];
  "new-session": [];
  "open-history": [];
}>();
</script>
<template>
  <!-- 持久会话列表 -->
  <section class="dw-nav-section dw-session-box" aria-label="持久 AI 研发会话列表">
    <div class="dw-section-head">
      <span class="dw-section-title">
        <MessageSquareCode :size="14" />
        <span>{{ tAgent("持久会话", "Sessions") }}</span>
        <em class="dw-count-badge dw-num">{{ sessions.length }}</em>
      </span>
      <button
        v-if="canExecuteSession && activeWorkspaceId"
        type="button"
        class="dw-mini-btn primary-tint"
        :class="{ active: activeSessionId === null }"
        aria-description="在当前工作区发起新的多轮 AI 会话"
        data-testid="new-session-btn"
        @click="emit('new-session')"
      >
        <Plus :size="14" />
        <span>{{ tAgent("新会话", "New Session") }}</span>
      </button>
    </div>

    <button
      v-if="canExecuteSession && activeWorkspaceId && !sessionReadDenied"
      type="button"
      class="dw-mini-btn"
      data-testid="native-history-btn"
      @click="emit('open-history')"
    >
      {{ tAgent("本机历史与分支", "Local History & Branches") }}
    </button>
    <p v-if="sessionReadDenied" class="dw-muted-hint">
      {{
        tAgent(
          "当前账号缺少研发会话读取权限 (dev.session/read)",
          "Missing session read permission (dev.session/read)",
        )
      }}
    </p>
    <SessionLibrary
      v-else-if="activeWorkspaceId"
      :key="activeWorkspaceId"
      :api="libraryApi"
      :workspace-id="activeWorkspaceId"
      :sessions="sessions"
      :active-id="activeSessionId"
      :can-execute="canExecuteSession"
      @select="(id, sequence) => emit('select-session', id, sequence)"
      @changed="emit('session-changed', $event)"
      @reload="emit('reload-sessions')"
    />
  </section>
</template>
