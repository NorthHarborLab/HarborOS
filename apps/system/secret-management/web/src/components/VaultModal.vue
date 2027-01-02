<script setup lang="ts">
import { FormModal, useAppFeedback } from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, ref } from "vue";
import { desktop, secrets } from "../api";
import { secretErrorView } from "../definitions/errors";
import { t } from "../i18n";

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

const feedback = useAppFeedback(desktop);

const setup = computed(() => props.requireMaster && !props.hasMaster);

const modalTitle = computed(() => {
  if (props.mode === "master" && setup.value) return t("vaultModal.setupMasterTitle");
  switch (props.mode) {
    case "master":
      return t("vaultModal.masterTitle");
    case "export":
      return t("vaultModal.exportTitle");
    case "restore":
      return t("vaultModal.restoreTitle");
    case "rename":
      return t("vaultModal.renameTitle");
    default:
      return t("vaultModal.deleteTitle");
  }
});

const confirmLabel = computed(() => {
  switch (props.mode) {
    case "master":
      return t("vaultModal.continue");
    case "export":
      return t("vaultModal.encryptDownload");
    case "restore":
      return t("vaultModal.import");
    case "rename":
      return t("common.save");
    default:
      return t("common.delete");
  }
});

const name = ref("");
const master = ref("");
const again = ref("");
const password = ref("");
const repeat = ref("");
const code = ref("");
const file = ref<File>();
const busy = ref(false);
const generation = ref(0);
let disposed = false;

function reset() {
  name.value =
    props.mode === "rename"
      ? (props.path.split("/").at(-1) ?? "")
      : props.mode === "restore"
        ? t("vaultModal.restoredFolderDefault")
        : "";
  master.value = "";
  again.value = "";
  password.value = "";
  repeat.value = "";
  code.value = "";
  file.value = undefined;
  generation.value += 1;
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
  const action = props.mode;
  const folder = name.value.trim();
  if (
    (action === "rename" || action === "restore") &&
    (!folder || folder.includes("/") || folder === "." || folder === "..")
  ) {
    await feedback.tip.error(t("folder.invalidName"));
    return;
  }
  if (
    props.requireMaster &&
    (!valid(master.value) || (setup.value && master.value !== again.value))
  ) {
    await feedback.tip.error(t("vaultModal.masterInvalid"));
    return;
  }
  if (action === "master") {
    emit("unlock", master.value);
    return;
  }
  if ((action === "export" || action === "restore") && !valid(password.value)) {
    await feedback.tip.error(t("vaultModal.recoveryPasswordInvalid"));
    return;
  }
  if (action === "export" && (password.value !== repeat.value || password.value === master.value)) {
    await feedback.tip.error(t("vaultModal.recoveryPasswordMismatch"));
    return;
  }
  if (props.mfa && !/^\d{6}$/.test(code.value)) {
    await feedback.tip.error(t("vaultModal.mfaInvalid"));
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
      emit("done", props.path, t("vaultModal.exportSuccess"));
    } else if (action === "restore") {
      if (!file.value || file.value.size > 1572864) throw new Error(t("vaultModal.fileTooLarge"));
      const archive = (await file.value.text()).trim();
      if (disposed) return;
      if (!archive.startsWith("mistyberry")) throw new Error(t("vaultModal.unrecognizedArchive"));
      const count = await secrets.restoreRecovery({
        ...auth,
        password: password.value,
        archive,
        folder,
      });
      if (!disposed) emit("done", folder, t("vaultModal.restoreSuccess", { count }));
    } else if (action === "rename") {
      await secrets.renameFolder({ ...auth, path: props.path, name: folder });
      if (!disposed)
        emit(
          "done",
          props.path.slice(0, props.path.lastIndexOf("/") + 1) + folder,
          t("vaultModal.renameSuccess"),
        );
    } else {
      await secrets.deleteFolder({ path: props.path, mfaCode });
      if (!disposed)
        emit("done", props.path.split("/").slice(0, -1).join("/"), t("vaultModal.deleteSuccess"));
    }
  } catch (e) {
    const view = secretErrorView(e);
    if (view.clearSensitive) reset();
    await feedback.tip.error(view.message);
  } finally {
    code.value = "";
    busy.value = false;
  }
}
</script>

<template>
  <FormModal
    :open="true"
    :maximizable="false"
    :title="modalTitle"
    :busy="busy"
    :confirm-text="confirmLabel"
    :show-reset="mode !== 'delete'"
    @confirm="submit"
    @reset="reset"
    @cancel="!busy && emit('close')"
  >
    <div class="secret-form">
      <p v-if="mode === 'export'" class="form-help">
        {{ t("vaultModal.exportHelp") }}
      </p>
      <p v-if="mode === 'restore'" class="form-help">
        {{ t("vaultModal.restoreHelp") }}
      </p>
      <p v-if="mode === 'rename'" class="form-help">
        {{ t("vaultModal.renameHelp", { path }) }}
      </p>
      <p v-if="mode === 'delete'">
        {{ t("vaultModal.deletePrompt", { path }) }}
      </p>
      <label v-if="mode === 'rename' || mode === 'restore'">
        {{ mode === "rename" ? t("folder.nameLabel") : t("folder.newNameLabel") }}
        <input v-model="name" maxlength="128" :disabled="busy" />
      </label>
      <label v-if="mode === 'restore'">
        {{ t("vaultModal.archiveFileLabel") }}
        <input
          :key="generation"
          type="file"
          accept=".mistyberryvault"
          :disabled="busy"
          @change="file = ($event.target as HTMLInputElement).files?.[0]"
        />
      </label>
      <label v-if="mode === 'export' || mode === 'restore'">
        {{ t("vaultModal.archivePasswordLabel") }}
        <input
          v-model="password"
          type="password"
          :placeholder="t('vaultModal.min12Placeholder')"
          maxlength="256"
          autocomplete="new-password"
          :disabled="busy"
        />
      </label>
      <label v-if="mode === 'export'">
        {{ t("vaultModal.archiveRepeatLabel") }}
        <input
          v-model="repeat"
          type="password"
          maxlength="256"
          autocomplete="new-password"
          :disabled="busy"
        />
      </label>
      <p v-if="setup" class="form-help">
        {{ t("vaultModal.setupHelp") }}
      </p>
      <label v-if="requireMaster">
        {{ setup ? t("vaultModal.setupMasterLabel") : t("vaultModal.personalMasterLabel") }}
        <input
          v-model="master"
          type="password"
          :placeholder="t('vaultModal.min12Placeholder')"
          maxlength="256"
          :autocomplete="setup ? 'new-password' : 'current-password'"
          :disabled="busy"
        />
      </label>
      <label v-if="setup">
        {{ t("vaultModal.confirmMasterLabel") }}
        <input
          v-model="again"
          type="password"
          maxlength="256"
          autocomplete="new-password"
          :disabled="busy"
        />
      </label>
      <label v-if="mfa">
        {{ t("usbModal.mfaLabel") }}
        <input
          v-model="code"
          inputmode="numeric"
          autocomplete="one-time-code"
          maxlength="6"
          :disabled="busy"
        />
      </label>
    </div>
  </FormModal>
</template>
