<script setup lang="ts">
import { ref, shallowRef, watch } from "vue";
import ContainerDialog from "./ContainerDialog.vue";
import type { DesktopDevWorkbench, DesktopDevContainer, DesktopSudo } from "@mistyberry/desktop-sdk";
import { matchesContainer, type TerminalTarget } from "../helpers/workspaceTerminal";
import type { RunStorage } from "../helpers/runProfiles";
import RunProfileDialog from "./RunProfileDialog.vue";
import WorkspaceTerminal from "@mistyberry/dev-editor/terminal";

import DebugDialog from "./DebugDialog.vue";
import type { DebugReader, TerminalLaunch } from "../helpers/debugSession";
import type { DebugSources } from "../helpers/debugSources";
const props = defineProps<{
  reader?: DebugReader;
  debugSources?: DebugSources;
  dirty: boolean;
  target: TerminalTarget;
  api: Pick<DesktopDevWorkbench, "workspaceTerminal" | "containerTerminal" | "workspaceContainer">;
  sudo: DesktopSudo;
  viewContainer: boolean;
  connectContainer: boolean;
  storage: RunStorage;
  visible: boolean;
}>();
const emit = defineEmits<{
  hide: [];
  close: [];
  focusPort: [port: number];
  "reveal-debug": [location: { path: string; line: number }];
}>();
const container = shallowRef<DesktopDevContainer>();
const inspecting = ref(false);
function startContainer(target: DesktopDevContainer) {
  if (
    !props.visible ||
    !props.viewContainer ||
    !props.connectContainer ||
    !matchesContainer(props.target, target) ||
    !inspecting.value ||
    launch.value ||
    container.value
  )
    return;
  inspecting.value = false;
  container.value = target;
  runningTab.value = true;
}
const configuring = ref(false);
const debugging = ref(false);
const launch = shallowRef<TerminalLaunch>();
const runningTab = ref(false);
const local = ref(true);

watch(
  () => props.reader,
  (reader) => {
    if (reader) return;
    debugging.value = false;
    if (launch.value?.purpose === "debug") closeRun();
  },
);
watch(
  () => [props.visible, props.viewContainer, props.connectContainer],
  () => {
    if (!props.visible || !props.viewContainer) inspecting.value = false;
    if (container.value && (!props.viewContainer || !props.connectContainer)) closeRun();
  },
  { flush: "sync" },
);
function preview(value: TerminalLaunch) {
  if (
    launch.value ||
    container.value ||
    (value.purpose === "debug"
      ? !debugging.value ||
        !props.reader ||
        props.dirty ||
        !props.visible ||
        value.root !== props.target.root
      : !configuring.value)
  )
    return;
  debugging.value = false;
  configuring.value = false;
  launch.value = value;
  runningTab.value = true;
}
function closeLocal() {
  debugging.value = false;
  configuring.value = false;
  inspecting.value = false;
  if (!launch.value && !container.value) return emit("close");
  local.value = false;
  runningTab.value = true;
}
function closeRun() {
  container.value = undefined;
  launch.value = undefined;
  runningTab.value = false;
  if (!local.value) emit("close");
}
</script>
<template>
  <WorkspaceTerminal
    v-if="local"
    :target="target"
    :api="api"
    :visible="visible && !runningTab"
    @hide="emit('hide')"
    @close="closeLocal"
  >
    <button v-if="container" class="button" type="button" @click="runningTab = true">
      切回容器
    </button>
    <button v-else-if="launch" class="button" type="button" @click="runningTab = true">
      切回运行终端
    </button>
    <button
      v-else
      class="button"
      type="button"
      data-testid="configure-run"
      @click="configuring = true"
    >
      运行配置
    </button>
    <button
      v-if="viewContainer && !launch && !container"
      class="button"
      type="button"
      data-testid="preview-container"
      @click="inspecting = true"
    >
      开发容器
    </button>
    <button
      v-if="reader && !launch && !container"
      type="button"
      class="button"
      data-testid="configure-debug"
      @click="debugging = true"
    >
      调试程序
    </button>
  </WorkspaceTerminal>
  <WorkspaceTerminal
    v-if="launch"
    :target="target"
    :api="api"
    :visible="visible && runningTab"
    :launch="launch"
    :reader="reader"
    :debug-sources="debugSources"
    :dirty="dirty"
    @reveal-debug="emit('reveal-debug', $event)"
    @focus-port="emit('focusPort', $event)"
    @hide="emit('hide')"
    @close="closeRun"
  >
    <button
      class="button"
      type="button"
      @click="
        local = true;
        runningTab = false;
      "
    >
      切回本地终端
    </button>
  </WorkspaceTerminal>
  <ContainerDialog
    v-if="inspecting && viewContainer"
    :target="target"
    :connect="connectContainer"
    :api="api"
    :sudo="sudo"
    @close="inspecting = false"
    @start="startContainer"
  />
  <WorkspaceTerminal
    v-if="container && viewContainer && connectContainer"
    :target="{ ...target, container }"
    :api="api"
    :visible="visible && runningTab"
    @hide="emit('hide')"
    @close="closeRun"
  >
    <button
      class="button"
      type="button"
      @click="
        local = true;
        runningTab = false;
      "
    >
      切回本地终端
    </button>
  </WorkspaceTerminal>
  <DebugDialog
    v-if="debugging && reader && visible"
    :reader="reader"
    :debug-sources="debugSources"
    :dirty="dirty"
    :root="target.root"
    @close="debugging = false"
    @preview="preview"
  />
  <RunProfileDialog
    v-if="configuring"
    :target="target"
    :storage="storage"
    @close="configuring = false"
    @preview="preview"
  />
</template>
