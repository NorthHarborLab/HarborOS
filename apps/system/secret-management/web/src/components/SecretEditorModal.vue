<script setup lang="ts">
import {
  DatePicker,
  FormModal,
  parseDatetimeLocalToUtcIso,
  useAppFeedback,
} from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, ref, watch } from "vue";
import { desktop } from "../api";
import { secretKindOptions, type SecretKindKey } from "../definitions/columns";
import { parseSecretData } from "../definitions/secretData";
import { formFromData, serializeSecretForm, type SecretValueNode } from "../definitions/secretForm";
import type { SecretDraft } from "../definitions/types";
import { t } from "../i18n";
import SecretValueNodeEditor from "./SecretValueNode.vue";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  initial: SecretDraft;
  editing: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [value: SecretDraft];
  dirtyChange: [value: boolean];
}>();

const feedback = useAppFeedback(desktop);

const path = ref("");
const kind = ref<SecretKindKey>("custom");
const generate = ref(false);
const hosts = ref("");
const days = ref(365);
const expiry = ref("");

const kindOptions = computed(() => secretKindOptions());

const templates: Record<SecretKindKey, Record<string, string>> = {
  apiKey: { apiKey: "" },
  ssh: { privateKey: "", passphrase: "", publicKey: "" },
  sshPassword: { password: "" },
  tls: { certificate: "", privateKey: "" },
  token: { token: "" },
  signing: { signingKey: "" },
  custom: {},
};

function chooseKind() {
  generate.value = kind.value === "tls";
  root.value = formFromData(templates[kind.value]);
}

const root = ref<SecretValueNode>(formFromData({}));
let snapshot: SecretDraft = { path: "", json: "{}" };

function currentJson(): string {
  if (root.value.type === "object" && root.value.entries.length === 0) return "{}";
  try {
    return serializeSecretForm(root.value).json;
  } catch {
    return "__invalid__";
  }
}

const dirty = computed(() => path.value !== snapshot.path || currentJson() !== snapshot.json);
watch(dirty, (value) => emit("dirtyChange", value));

watch(
  () => props.open,
  (open) => {
    if (open) resetFrom(props.initial);
    else clear();
  },
);

function resetFrom(value: SecretDraft) {
  kind.value = "custom";
  generate.value = false;
  hosts.value = "";
  days.value = 365;
  expiry.value = "";
  snapshot = { ...value };
  path.value = value.path;
  root.value = formFromData(parseSecretData(value.json));
}

function submit() {
  if (props.busy) return;
  if (!path.value.trim() || path.value.startsWith("/") || path.value.endsWith("/")) {
    void feedback.tip.error(t("editor.pathInvalid"));
    return;
  }
  try {
    if (
      generate.value &&
      kind.value === "tls" &&
      (!hosts.value.trim() || !Number.isInteger(days.value) || days.value < 1 || days.value > 3650)
    )
      throw new Error(t("editor.tlsInvalid"));
    const value = generate.value ? { json: "{}" } : serializeSecretForm(root.value);
    const material = props.editing
      ? undefined
      : {
          kind: kind.value,
          generate: generate.value,
          ...(kind.value === "tls" && generate.value
            ? { hosts: hosts.value.trim(), days: days.value }
            : {}),
          ...(kind.value !== "tls" && expiry.value
            ? {
                expiresAt: (() => {
                  const iso = parseDatetimeLocalToUtcIso(expiry.value);
                  if (!iso) throw new Error(t("editor.expiryInvalid"));
                  return iso;
                })(),
              }
            : {}),
        };
    emit("submit", {
      path: path.value.trim(),
      json: value.json,
      material,
      version: props.initial.version,
    });
  } catch (reason) {
    void feedback.notifyError(reason, t("editor.formatInvalid"));
  }
}

function clear() {
  snapshot = { path: "", json: "{}" };
  path.value = "";
  root.value = formFromData({});
}

onBeforeUnmount(clear);
</script>

<template>
  <FormModal
    :open="open"
    :busy="busy"
    :title="editing ? t('editor.editTitle') : t('editor.createTitle')"
    :confirm-text="editing ? t('common.save') : t('common.create')"
    @cancel="emit('cancel')"
    @reset="resetFrom(snapshot)"
    @confirm="submit"
  >
    <div class="secret-form">
      <label>
        {{ t("editor.pathLabel") }}
        <input
          v-model="path"
          :disabled="editing || busy"
          maxlength="512"
          autocomplete="off"
          :placeholder="t('editor.pathPlaceholder')"
        />
      </label>
      <div v-if="!editing" class="material-options">
        <label>
          {{ t("editor.kindLabel") }}
          <select v-model="kind" :disabled="busy" @change="chooseKind">
            <option v-for="option in kindOptions" :key="option.key" :value="option.key">
              {{ option.label }}
            </option>
          </select>
        </label>
        <label v-if="kind !== 'custom'">
          {{ t("editor.createModeLabel") }}
          <select v-model="generate" :disabled="busy">
            <option :value="false">{{ t("editor.importMaterial") }}</option>
            <option :value="true">
              {{
                kind === "ssh"
                  ? t("editor.genSsh")
                  : kind === "sshPassword"
                    ? t("editor.genPassword")
                    : kind === "tls"
                      ? t("editor.genTls")
                      : t("editor.genSecret")
              }}
            </option>
          </select>
        </label>
        <template v-if="kind === 'tls' && generate">
          <label>
            {{ t("editor.hostsLabel") }}
            <input
              v-model="hosts"
              :disabled="busy"
              :placeholder="t('editor.hostsPlaceholder')"
              maxlength="1024"
            />
          </label>
          <label>
            {{ t("editor.daysLabel") }}
            <input v-model.number="days" :disabled="busy" type="number" min="1" max="3650" />
          </label>
        </template>
        <div v-else-if="kind !== 'tls'" class="expiry-field">
          <span>{{ t("editor.expiryLabel") }}</span>
          <DatePicker
            v-model="expiry"
            mode="datetime"
            :aria-label="t('editor.expiryAria')"
            :disabled="busy"
          />
        </div>
      </div>
      <p v-if="kind === 'ssh'" class="form-help">
        {{ t("editor.sshHelp") }}
      </p>
      <p v-if="kind === 'sshPassword'" class="form-help">
        {{ t("editor.sshPasswordHelp") }}
      </p>
      <p v-if="kind === 'tls'" class="form-help">
        {{ generate ? t("editor.tlsGenHelp") : t("editor.tlsImportHelp") }}
      </p>
      <section v-if="!generate" class="secret-fields-section" :aria-label="t('editor.fieldsAria')">
        <header>
          <strong>{{ t("editor.fieldsAria") }}</strong>
          <span>{{ t("editor.fieldsHint") }}</span>
        </header>
        <fieldset class="secret-fields-control" :disabled="busy">
          <SecretValueNodeEditor :node="root" root />
        </fieldset>
      </section>
      <p v-else class="form-help">{{ t("editor.genNotice") }}</p>
      <p class="form-help">{{ t("editor.footerHelp") }}</p>
    </div>
  </FormModal>
</template>
