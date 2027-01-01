<script setup lang="ts">
import {
  CheckCircle2,
  FolderGit2,
  GitBranch,
  Layers,
  Pencil,
  Plus,
  Settings2,
  RefreshCw,
  Trash2,
  XCircle,
} from "lucide-vue-next";
import { computed } from "vue";
import { apiMode, routeName } from "../helpers/engineRoutes";
import { tAgent } from "../agentLocale";

import type {
  DesktopDevEngineInfo,
  DesktopDevProject,
  DesktopDevWorkspace,
} from "../definitions/types";
const props = defineProps<{
  engines: DesktopDevEngineInfo[];
  enginesRefreshing?: boolean;
  projects: DesktopDevProject[];
  activeProjectId: string | null;
  activeProject: DesktopDevProject | null;
  workspaces: DesktopDevWorkspace[];
  activeWorkspaceId: string | null;
  canManageProject: boolean;
}>();

const emit = defineEmits<{
  "refresh-engines": [];
  "manage-engines": [];
  "select-project": [projectId: string | null];
  "create-project": [];
  "edit-project": [];
  "open-project-directory": [];
  "select-workspace": [workspaceId: string];
  "create-workspace": [];
  "delete-workspace": [workspace: DesktopDevWorkspace];
}>();

const normalizedEngines = computed(() =>
  props.engines.map((engine) => ({
    ...engine,
    shortLabel: engine.engine === "custom" ? "API" : engine.engine,
  })),
);

function onProjectSelectChange(event: Event): void {
  const value = (event.target as HTMLSelectElement).value;
  emit("select-project", value || null);
}
</script>

<template>
  <aside class="dw-left-pane" aria-label="项目和工作区">
    <!-- 顶部引擎探测状态徽标 -->
    <section class="dw-engine-strip" :aria-label="tAgent('引擎状态', 'Engine status')">
      <div
        v-for="item in normalizedEngines"
        :key="item.engine"
        class="dw-engine-chip"
        :data-available="item.available"
        :data-testid="`engine-badge-${item.engine}`"
      >
        <CheckCircle2 v-if="item.available" :size="14" />
        <XCircle v-else :size="14" />
        <strong class="dw-mono">{{ item.shortLabel }}</strong>
        <span class="dw-engine-ver dw-num">
          {{
            item.available
              ? item.version || tAgent("已就绪", "Ready")
              : item.engine === "custom"
                ? tAgent("未配置", "Unconfigured")
                : tAgent("不可用", "Unavailable")
          }}
        </span>
      </div>
      <button
        type="button"
        class="dw-icon-action"
        data-testid="manage-engines-btn"
        :aria-label="tAgent('打开 AI 引擎管理', 'Manage AI engines')"
        @click="emit('manage-engines')"
      >
        <Settings2 :size="14" />
      </button>
      <button
        type="button"
        class="dw-icon-action"
        data-testid="refresh-cli-engines-btn"
        aria-label="刷新本机 CLI 状态"
        :disabled="enginesRefreshing"
        @click="emit('refresh-engines')"
      >
        <RefreshCw :size="14" />
      </button>
    </section>

    <!-- 项目切换与管理 -->
    <section class="dw-nav-section dw-project-box" aria-label="研发项目选择">
      <div class="dw-section-head">
        <span class="dw-section-title">
          <FolderGit2 :size="14" />
          <span>{{ tAgent("研发项目", "Projects") }}</span>
          <em class="dw-count-badge dw-num">{{ projects.length }}</em>
        </span>
        <div class="dw-head-actions">
          <button
            type="button"
            class="dw-mini-btn"
            aria-description="打开项目列表管理"
            data-testid="open-project-directory"
            @click="emit('open-project-directory')"
          >
            <Layers :size="14" />
            <span>{{ tAgent("列表", "List") }}</span>
          </button>
          <button
            v-if="canManageProject && activeProject"
            type="button"
            class="dw-mini-btn"
            aria-label="编辑当前项目配置"
            data-testid="edit-active-project"
            @click="emit('edit-project')"
          >
            <Pencil :size="14" />
          </button>
          <button
            v-if="canManageProject"
            type="button"
            class="dw-mini-btn primary-tint"
            aria-description="绑定或新建宿主机 Git 项目"
            data-testid="create-project-btn"
            @click="emit('create-project')"
          >
            <Plus :size="14" />
            <span>{{ tAgent("新建", "New") }}</span>
          </button>
        </div>
      </div>

      <div v-if="projects.length > 0" class="dw-project-select-wrap">
        <select
          class="dw-select"
          aria-label="切换当前研发项目"
          :value="activeProjectId ?? ''"
          data-testid="project-switcher"
          @change="onProjectSelectChange"
        >
          <option v-for="proj in projects" :key="proj.id" :value="proj.id">
            {{ proj.name }} ({{
              routeName(proj.defaultEngine === "custom" ? apiMode(proj) : proj.defaultEngine)
            }})
          </option>
        </select>
        <p v-if="activeProject" class="dw-project-path dw-mono">
          {{ activeProject.rootPath }}
        </p>
      </div>
      <div v-else class="dw-inline-empty">
        <span>{{
          tAgent("尚未登记宿主机 Git 仓库", "No host Git repositories registered yet")
        }}</span>
        <button
          v-if="canManageProject"
          type="button"
          class="button primary dw-compact-cta"
          @click="emit('create-project')"
        >
          <Plus :size="14" />
          <span>{{ tAgent("绑定首个项目", "Bind First Project") }}</span>
        </button>
      </div>
    </section>

    <!-- 并行工作区 (Git Worktrees) -->
    <section class="dw-nav-section dw-worktree-box" aria-label="并行 Git Worktree 工作区">
      <div class="dw-section-head">
        <span class="dw-section-title">
          <GitBranch :size="14" />
          <span>{{ tAgent("并行工作区", "Workspaces") }}</span>
          <em class="dw-count-badge dw-num">{{ workspaces.length }}</em>
        </span>
        <button
          v-if="canManageProject && activeProject"
          type="button"
          class="dw-mini-btn primary-tint"
          aria-description="切出独立分支的并行 Git Worktree"
          data-testid="create-worktree-btn"
          @click="emit('create-workspace')"
        >
          <Plus :size="14" />
          <span>{{ tAgent("并行分支", "Worktree") }}</span>
        </button>
      </div>

      <div v-if="workspaces.length > 0" class="dw-worktree-list" role="list">
        <div
          v-for="ws in workspaces"
          :key="ws.id"
          role="listitem"
          class="dw-worktree-item"
          :class="{ active: ws.id === activeWorkspaceId }"
        >
          <button
            type="button"
            class="dw-worktree-main"
            :aria-description="`${ws.name}\n分支: ${ws.branchName}\n路径: ${ws.worktreePath}`"
            @click="emit('select-workspace', ws.id)"
          >
            <div class="dw-worktree-top">
              <strong class="dw-truncate">{{ ws.name }}</strong>
              <span class="dw-tag" :data-tone="ws.isPrimary ? 'info' : 'neutral'">
                {{ ws.isPrimary ? tAgent("主工作区", "Primary") : "Worktree" }}
              </span>
            </div>
            <div class="dw-worktree-sub">
              <span class="dw-mono dw-truncate">{{ ws.branchName }}</span>
              <span v-if="ws.existsOnDisk === false" class="dw-tag" data-tone="danger">
                {{ tAgent("目录缺失", "Missing") }}
              </span>
            </div>
          </button>
          <button
            v-if="!ws.isPrimary && canManageProject"
            type="button"
            class="dw-icon-action danger-hover"
            :aria-label="`移除工作区 ${ws.name}`"
            @click.stop="emit('delete-workspace', ws)"
          >
            <Trash2 :size="14" />
          </button>
        </div>
      </div>
      <p v-else class="dw-muted-hint">
        {{ tAgent("请先选择或创建研发项目", "Select or create a project first") }}
      </p>
    </section>
  </aside>
</template>
