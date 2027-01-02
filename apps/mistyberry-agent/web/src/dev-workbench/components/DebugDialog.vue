<script setup lang="ts">
import { computed, watch, onBeforeUnmount, ref } from "vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import {
  previewDebug,
  debugSource,
  debugRuntimes,
  type DebugLaunch,
  type DebugReader,
} from "../helpers/debugSession";
import type { DebugSources } from "../helpers/debugSources";
import { debugLanguage, isTypeScriptEntry } from "@mistyberry/dev-editor/helpers/debugLanguages";

const props = defineProps<{
  reader: DebugReader;
  root: string;
  dirty: boolean;
  debugSources?: DebugSources;
}>();
const emit = defineEmits<{ close: []; preview: [launch: DebugLaunch] }>();
const initial =
  debugSource(props.debugSources, props.root, props.debugSources?.active ?? "")?.path ?? "";
const path = ref(initial);
const lines = computed(() => debugSource(props.debugSources, props.root, path.value)?.lines ?? []);
const runtime = ref("");
const busy = ref(false);
const error = ref("");
const engine = computed(() => debugLanguage(path.value));
const native = computed(() => engine.value === "gdb");
const program = ref("");
watch(engine, () => {
  runtime.value = "";
  program.value = "";
});
let closed = false;
onBeforeUnmount(() => {
  closed = true;
});
function reset() {
  if (busy.value) return;
  path.value = initial;
  program.value = "";
  runtime.value = "";
  error.value = "";
}
async function preview() {
  if (busy.value || props.dirty) return;
  busy.value = true;
  error.value = "";
  try {
    const sources = props.debugSources;
    const launch = await previewDebug(
      props.reader,
      props.root,
      path.value,
      runtime.value,
      sources,
      program.value,
    );
    if (sources !== props.debugSources) throw Error("编辑器已变化，请重新预览");
    if (!closed && !props.dirty) emit("preview", launch);
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : tFeedback("debugPreviewFailed");
    void agentFeedback.tip.error(error.value);
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <FormModal
    open
    title="调试工作区程序"
    confirm-text="预览调试"
    :busy="busy"
    :confirm-disabled="dirty || !path || (native && !program)"
    @confirm="preview"
    @reset="reset"
    @cancel="emit('close')"
  >
    <div class="dw-single-form-stack" data-testid="debug-form">
      <strong class="dw-mono">{{ root }}</strong>
      <label class="dw-field"
        ><span class="dw-field-label">入口文件 · 工作区相对路径</span>
        <input
          class="dw-mono"
          v-model="path"
          :disabled="busy"
          maxlength="1024"
          autocomplete="off"
          spellcheck="false"
          placeholder="例如 main.py、app.js、app.ts 或 src/main.cpp"
          @input="error = ''"
        />
      </label>
      <label v-if="native" class="dw-field">
        <span class="dw-field-label">可执行文件 · 工作区相对路径</span>
        <input
          class="dw-mono"
          v-model="program"
          data-testid="debug-executable"
          :disabled="busy"
          maxlength="1024"
          autocomplete="off"
          spellcheck="false"
          placeholder="例如 build/example"
          @input="error = ''"
        />
      </label>
      <label class="dw-field"
        ><span class="dw-field-label">{{ native ? "GDB" : "解释器" }} 路径 · 可选</span>
        <input
          class="dw-mono"
          v-model="runtime"
          data-testid="debug-runtime"
          :disabled="busy"
          maxlength="1024"
          autocomplete="off"
          spellcheck="false"
          :placeholder="engine ? debugRuntimes[engine] : 'Linux 绝对路径'"
          @input="error = ''"
        />
      </label>
      <p v-if="lines.length" class="dw-modal-lead" data-testid="debug-marker-preview">
        入口标记 · 第 {{ lines.join("、") }} 行。请在调试器提示符下逐行应用。
      </p>
      <p class="dw-modal-lead">
        请先保存修改。调试使用本机账号，可读写其他目录和访问网络。仅使用可信项目、工具与启动配置。
      </p>
      <p class="dw-modal-lead" v-if="engine === 'pdb'">
        Python 使用隔离模式，pdb 仍会读取用户和工作区的 .pdbrc。
      </p>
      <p class="dw-modal-lead" v-else-if="native">
        先用 -g -O0 编译匹配源码的 Linux 程序（最多 4
        MiB）。确认后只加载本地符号，请核对源码与程序，在 (gdb) 提示符下点“启动”运行至 main。
      </p>
      <p class="dw-modal-lead" v-else-if="engine === 'node'">
        Node.js Inspector
        将监听本机随机回环端口。同机其他用户可能接管进程，仅在可信的单用户主机上使用。 等待 Break on
        start 后再操作。
        <template v-if="isTypeScriptEntry(path)"
          >需 Node 默认启用类型擦除，不转译枚举等语法，不处理 TSX、声明文件或 tsconfig
          映射。</template
        >
      </p>
      <p class="dw-modal-lead" v-else>
        支持 Python、JavaScript、可擦除类型的 TypeScript 及 C/C++ 源文件。
      </p>
      <p v-if="dirty" class="dw-field-hint">{{ tFeedback("saveEditorFirst") }}</p>
    </div>
  </FormModal>
</template>
<style scoped>
strong {
  overflow-wrap: anywhere;
  font-size: 13px;
}
</style>
