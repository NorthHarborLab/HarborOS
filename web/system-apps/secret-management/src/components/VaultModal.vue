<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref, onBeforeUnmount } from "vue";
import { secrets } from "../api";
import { secretErrorView } from "../definitions/errors";

const props = defineProps<{
  mode: "master" | "export" | "restore" | "rename" | "delete";
  path: string;
  hasMaster: boolean;
  requireMaster: boolean;
  mfa: boolean;
}>();
const emit = defineEmits<{
  close: [];
  unlock: [password: string];
  done: [path: string, message: string];
}>();
const titles = {
  master: "验证主密码",
  export: "导出加密恢复包",
  restore: "导入恢复包",
  rename: "编辑文件夹",
  delete: "删除文件夹",
};
const confirm = {
  master: "继续",
  export: "加密并下载",
  restore: "导入",
  rename: "保存",
  delete: "删除",
};
const setup = computed(() => props.requireMaster && !props.hasMaster);
const name = ref(""),
  master = ref(""),
  again = ref(""),
  password = ref(""),
  repeat = ref(""),
  code = ref(""),
  error = ref("");
const file = ref<File>(),
  busy = ref(false),
  generation = ref(0);
let disposed = false;
function reset() {
  name.value =
    props.mode === "rename"
      ? props.path.split("/").at(-1)!
      : props.mode === "restore"
        ? "恢复的密钥"
        : "";
  master.value = again.value = password.value = repeat.value = code.value = error.value = "";
  file.value = undefined;
  generation.value++;
}
reset();
onBeforeUnmount(() => {
  disposed = true;
  reset();
});
function valid(value: string) {
  return value.length >= 12 && value.length <= 256 && Boolean(value.trim());
}
function download(value: string) {
  const url = URL.createObjectURL(new Blob([value], { type: "application/octet-stream" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = "MistyBerry-" + new Date().toISOString().slice(0, 10) + ".mistyberryvault";
  document.body.append(link);
  link.click();
  link.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 30000);
}
async function submit() {
  if (busy.value) return;
  error.value = "";
  const action = props.mode;
  const folder = name.value.trim();
  if (
    (action === "rename" || action === "restore") &&
    (!folder || folder.includes("/") || folder === "." || folder === "..")
  ) {
    error.value = "请输入单个文件夹名称";
    return;
  }
  if (
    props.requireMaster &&
    (!valid(master.value) || (setup.value && master.value !== again.value))
  ) {
    error.value = "主密码需为 12 至 256 位，首次设置时请确认两次输入一致";
    return;
  }
  if (action === "master") {
    emit("unlock", master.value);
    return;
  }
  if ((action === "export" || action === "restore") && !valid(password.value)) {
    error.value = "恢复包密码需为 12 至 256 位";
    return;
  }
  if (action === "export" && (password.value !== repeat.value || password.value === master.value)) {
    error.value = "请确认两次恢复包密码一致，并与主密码不同";
    return;
  }
  if (props.mfa && !/^\d{6}$/.test(code.value)) {
    error.value = "请输入本次六位动态码";
    return;
  }
  const mfaCode = props.mfa ? code.value : undefined;
  const auth = { mfaCode, masterPassword: props.requireMaster ? master.value : undefined };
  busy.value = true;
  try {
    if (action === "export") {
      const archive = await secrets.exportRecovery({ ...auth, password: password.value });
      if (disposed) return;
      download(archive);
      emit("done", props.path, "已请求下载加密恢复包，请妥善保管文件和密码");
    } else if (action === "restore") {
      if (!file.value || file.value.size > 1572864)
        throw new Error("请选择不超过 1.5 MiB 的恢复包");
      const archive = (await file.value.text()).trim();
      if (disposed) return;
      if (!archive.startsWith("mistyberry")) throw new Error("无法识别此恢复包");
      const count = await secrets.restoreRecovery({
        ...auth,
        password: password.value,
        archive,
        folder,
      });
      if (!disposed) emit("done", folder, "已恢复 " + count + " 条密钥");
    } else if (action === "rename") {
      await secrets.renameFolder({ ...auth, path: props.path, name: folder });
      if (!disposed)
        emit(
          "done",
          props.path.slice(0, props.path.lastIndexOf("/") + 1) + folder,
          "文件夹已重命名",
        );
    } else {
      await secrets.deleteFolder({ path: props.path, mfaCode });
      if (!disposed) emit("done", props.path.split("/").slice(0, -1).join("/"), "文件夹已删除");
    }
  } catch (e) {
    const view = secretErrorView(e);
    if (view.clearSensitive) reset();
    error.value = view.message;
  } finally {
    code.value = "";
    busy.value = false;
  }
}
</script>
<template>
  <FormModal
    :open="true"
    :title="mode === 'master' && setup ? '设置个人主密码' : titles[mode]"
    :busy="busy"
    :confirm-text="confirm[mode]"
    :show-reset="mode !== 'delete'"
    @confirm="submit"
    @reset="reset"
    @cancel="!busy && emit('close')"
  >
    <div class="secret-form">
      <p v-if="mode === 'export'" class="form-help">
        包含当前账号的文件夹和未删除密钥的当前版本。恢复无需原 TPM，请将密码和恢复包分开保管。
      </p>
      <p v-if="mode === 'restore'" class="form-help">
        在根目录下创建新文件夹，使用本机保护方式重新加密，不覆盖原有密钥。
      </p>
      <p v-if="mode === 'rename'" class="form-help">
        将同步更新 {{ path }} 下所有子目录和有效密钥的路径，外部路径引用需单独更新。
      </p>
      <p v-if="mode === 'delete'">确认删除文件夹「{{ path }}」？仅可删除空文件夹。</p>
      <label v-if="mode === 'rename' || mode === 'restore'"
        >{{ mode === "rename" ? "文件夹名称" : "新文件夹名称"
        }}<input v-model="name" maxlength="128" :disabled="busy"
      /></label>
      <label v-if="mode === 'restore'"
        >加密恢复包<input
          :key="generation"
          type="file"
          accept=".mistyberryvault"
          :disabled="busy"
          @change="file = ($event.target as HTMLInputElement).files?.[0]"
      /></label>
      <label v-if="mode === 'export' || mode === 'restore'"
        >恢复包密码<input
          v-model="password"
          type="password"
          placeholder="至少 12 位"
          maxlength="256"
          autocomplete="new-password"
          :disabled="busy"
      /></label>
      <label v-if="mode === 'export'"
        >确认恢复包密码<input
          v-model="repeat"
          type="password"
          maxlength="256"
          autocomplete="new-password"
          :disabled="busy"
      /></label>
      <p v-if="setup" class="form-help">
        本机没有 TPM。为当前账号设置独立主密码，遗忘后无法重置解密，请及时导出恢复包。
      </p>
      <label v-if="requireMaster"
        >{{ setup ? "设置主密码" : "个人主密码"
        }}<input
          v-model="master"
          type="password"
          placeholder="至少 12 位"
          maxlength="256"
          :autocomplete="setup ? 'new-password' : 'current-password'"
          :disabled="busy"
      /></label>
      <label v-if="setup"
        >确认主密码<input
          v-model="again"
          type="password"
          maxlength="256"
          autocomplete="new-password"
          :disabled="busy"
      /></label>
      <label v-if="mfa"
        >动态验证码<input
          v-model="code"
          inputmode="numeric"
          autocomplete="one-time-code"
          maxlength="6"
          :disabled="busy"
      /></label>
      <p v-if="error" class="form-error" role="alert">{{ error }}</p>
    </div>
  </FormModal>
</template>
