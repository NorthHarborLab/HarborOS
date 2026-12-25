<script lang="ts">
  import { FormModal } from "@harbor/ui";
  import { kernelApi, type AuthMeDto } from "./api";
  import { t } from "../i18n/messages";

  interface Props {
    open: boolean;
    me: AuthMeDto;
    onclose: () => void;
    onelevated: (updated: AuthMeDto) => void;
  }

  let { open, me, onclose, onelevated }: Props = $props();

  let password = $state("");
  let totpCode = $state("");
  let saving = $state(false);
  let errorMsg = $state("");

  async function submitElevation() {
    if (!password || saving) return;
    saving = true;
    errorMsg = "";
    try {
      const updated = await kernelApi.elevateSudo({
        password,
        totpCode: me.totpEnabled ? totpCode.trim() : undefined,
      });
      password = "";
      totpCode = "";
      onelevated(updated);
      onclose();
    } catch (err) {
      errorMsg = err instanceof Error ? err.message : "Sudo failed";
    } finally {
      saving = false;
    }
  }
</script>

<FormModal
  {open}
  title={t("desktop.sudo.title")}
  maximizable={false}
  {saving}
  cancelLabel={t("common.cancel")}
  confirmLabel={t("common.confirm")}
  onclose={() => {
    password = "";
    totpCode = "";
    errorMsg = "";
    onclose();
  }}
  onconfirm={submitElevation}
>
  <p class="sudo-desc">{t("desktop.sudo.desc")}</p>
  {#if errorMsg}
    <div class="sudo-err">{errorMsg}</div>
  {/if}
  <div class="sudo-fields">
    <label class="field">
      <span>{t("auth.password")}</span>
      <input type="password" required bind:value={password} disabled={saving} />
    </label>
    {#if me.totpEnabled}
      <label class="field">
        <span>{t("auth.totpCode")}</span>
        <input
          type="text"
          inputmode="numeric"
          maxlength="6"
          required
          bind:value={totpCode}
          disabled={saving}
        />
      </label>
    {/if}
  </div>
</FormModal>

<style>
  .sudo-desc {
    margin: 0 0 12px 0;
    font-size: 13px;
    color: var(--text-muted);
  }

  .sudo-err {
    margin-bottom: 12px;
    padding: 8px 10px;
    font-size: 12px;
    color: var(--danger);
    background: var(--danger-soft);
    border-radius: 4px;
  }

  .sudo-fields {
    display: flex;
    flex-direction: column;
    gap: 12px;
  }

  .field {
    display: flex;
    flex-direction: column;
    gap: 5px;
  }

  .field > span {
    font-size: 13px;
    font-weight: 500;
  }
</style>
