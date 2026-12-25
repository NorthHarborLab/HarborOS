<script lang="ts">
  import { BUILTIN_LOCALES, copyTextSafe, sha256Hex } from "@harbor/app-sdk";
  import { ACCENT_PRESETS, harborEnv } from "@harbor/app-sdk/svelte";
  import { Check, Copy } from "@lucide/svelte";
  import { HarborApiError, kernelApi, type AuthMeDto } from "../core/api";
  import { desktopStorage } from "../core/storage.svelte";
  import { t } from "../i18n/messages";

  interface Props {
    me: AuthMeDto;
    onUserUpdated: (updated: AuthMeDto) => void;
  }

  let { me, onUserUpdated }: Props = $props();
  const tabs = ["appearance", "security", "lockscreen"] as const;
  const zones = ["Asia/Shanghai", "UTC", "America/New_York", "Europe/London", "Asia/Tokyo", "system"];
  const en = $derived(harborEnv.locale === "en-US");
  let tab = $state<typeof tabs[number]>("appearance");
  let displayName = $derived(me.displayName);
  let timeZoneId = $derived(me.timeZoneId);
  let currentPassword = $state("");
  let newPassword = $state("");
  let secret = $state("");
  let code = $state("");
  let password = $state("");
  let pin = $state("");
  let busy = $state(false);
  let message = $state("");
  let error = $state("");
  let copied = $state(false);
  const hasPin = $derived(!!desktopStorage.readJson<string | null>("shell", "lockPinHash", null));

  function selectTab(next: typeof tab) {
    if (next === tab) return;
    tab = next;
    message = error = "";
    currentPassword = newPassword = secret = code = password = pin = "";
    copied = false;
  }

  async function run(action: () => Promise<void>, success = "common.saved") {
    if (busy) return;
    busy = true;
    message = error = "";
    try {
      await action();
      message = success;
    } catch (cause) {
      error = cause instanceof HarborApiError ? cause.message : (en ? "Operation failed. Try again." : "操作失败，请重试。");
    } finally {
      busy = false;
    }
  }

  function preferences(preferredLocale = harborEnv.locale) {
    const previous = harborEnv.locale;
    harborEnv.setLocale(preferredLocale);
    void run(async () => {
      try {
        const updated = await kernelApi.updatePreferences({
          displayName: displayName.trim(), preferredLocale, timeZoneId,
        });
        harborEnv.setTimeZone(updated.timeZoneId);
        onUserUpdated(updated);
      } catch (cause) {
        harborEnv.setLocale(previous);
        throw cause;
      }
    }, "settings.profileSaved");
  }

  function changePassword() {
    void run(async () => {
      await kernelApi.changePassword({ currentPassword, newPassword });
      currentPassword = newPassword = "";
    }, "settings.pwdChanged");
  }

  function toggleTotp() {
    void run(async () => {
      const updated = me.totpEnabled
        ? await kernelApi.disableTotp(password)
        : await kernelApi.enableTotp(code);
      password = secret = code = "";
      copied = false;
      onUserUpdated(updated);
    });
  }

  function savePin() {
    const hash = pin ? sha256Hex("harbor-pin:" + me.id + ":" + pin) : null;
    void run(async () => {
      await desktopStorage.writeJson("shell", "lockPinHash", hash);
      pin = "";
    });
  }
</script>

<div class="settings tabular-nums">
  <nav>
    {#each tabs as name}
      <button disabled={busy} aria-pressed={tab === name} onclick={() => selectTab(name)}>{t("settings.tab." + name)}</button>
    {/each}
  </nav>
  {#if error}<div role="alert">{error}</div>
  {:else if message}<div role="status">{t(message)}</div>{/if}
  <fieldset disabled={busy}>
    {#if tab === "appearance"}
      <form onsubmit={e => { e.preventDefault(); preferences(); }}>
        <label>{t("settings.language")}
          <select value={harborEnv.locale} onchange={e => preferences(e.currentTarget.value)}>
            {#each BUILTIN_LOCALES as locale}<option value={locale.code}>{locale.nativeName}</option>{/each}
          </select>
        </label>
        <label>{t("auth.displayName")}<input required bind:value={displayName} /></label>
        <label>{t("settings.timezone")}
          <select bind:value={timeZoneId}>
            {#each zones as zone}
              <option value={zone}>{zone === "system" ? (en ? "System default" : "跟随系统") : zone}</option>
            {/each}
          </select>
        </label>
        <button class="button primary" disabled={!displayName.trim()}>{t("common.save")}</button>
      </form>
      <section>
        <label>{t("settings.theme")}
          <select value={harborEnv.theme} onchange={e => harborEnv.setTheme(e.currentTarget.value === "dark" ? "dark" : "light")}>
            {#each ["dark", "light"] as mode}<option value={mode}>{t("settings.theme." + mode)}</option>{/each}
          </select>
        </label>
        <div class="row">
          {t("settings.accent")}
          <div class="colors">
            {#each ACCENT_PRESETS as p}
              <button class="swatch" title={en ? p.labelEn : p.labelZh} aria-label={en ? p.labelEn : p.labelZh}
                style:--swatch={p[harborEnv.theme]} aria-pressed={harborEnv.presetId === p.id}
                onclick={() => harborEnv.setAccentPreset(p.id)}>
                {#if harborEnv.presetId === p.id}<Check size={16} />{/if}
              </button>
            {/each}
          </div>
        </div>
        <label>{t("settings.gpu")}
          <select value={harborEnv.gpuProfile} onchange={e => harborEnv.setGpuProfile(e.currentTarget.value === "low" ? "low" : "standard")}>
            {#each ["standard", "low"] as profile}<option value={profile}>{t("settings.gpu." + profile)}</option>{/each}
          </select>
        </label>
      </section>
    {:else if tab === "security"}
      <form onsubmit={e => { e.preventDefault(); changePassword(); }}>
        <label>{t("settings.currentPwd")}<input type="password" required autocomplete="current-password" bind:value={currentPassword} /></label>
        <label>{t("settings.newPwd")}<input type="password" required minlength="8" autocomplete="new-password" bind:value={newPassword} /></label>
        <button class="button primary">{t("settings.changePwdBtn")}</button>
      </form>
      <form onsubmit={e => { e.preventDefault(); toggleTotp(); }}>
        <h2>{t("settings.totp.title")}</h2>
        <span>{t(me.totpEnabled ? "settings.totp.enabled" : "settings.totp.disabled")}</span>
        {#if me.totpEnabled}
          <label>{t("settings.currentPwd")}<input type="password" required autocomplete="current-password" bind:value={password} /></label>
          <button class="button">{t("settings.totp.disable")}</button>
        {:else if secret}
          <div class="row">
            {t("settings.totp.secret")}
            <div class="secret">
              <code>{secret}</code>
              <button type="button" class="button" aria-label={en ? "Copy secret" : "复制密钥"}
                onclick={async () => {
                  copied = await copyTextSafe(secret);
                  error = copied ? "" : (en ? "Copy the key manually." : "请手动复制密钥。");
                }}>
                {#if copied}<Check size={16} />{:else}<Copy size={16} />{/if}
              </button>
            </div>
          </div>
          <label>{t("auth.totpCode")}
            <input required pattern={"[0-9]{6}"} maxlength="6" inputmode="numeric" autocomplete="one-time-code"
              bind:value={code} placeholder={t("auth.totpPlaceholder")} />
          </label>
          <button class="button primary">{t("settings.totp.verifyEnable")}</button>
        {:else}
          <button type="button" class="button" onclick={() => run(async () => {
            secret = (await kernelApi.setupTotp()).secretBase32;
          }, "")}>{t("settings.totp.setup")}</button>
        {/if}
      </form>
    {:else}
      <form onsubmit={e => { e.preventDefault(); savePin(); }}>
        <label>{t("settings.pin.label")}
          <input type="password" inputmode="numeric" autocomplete="new-password" bind:value={pin} />
        </label>
        <button class="button primary" disabled={!pin && !hasPin}>
          {hasPin && !pin ? (en ? "Clear PIN" : "清除 PIN") : t("settings.pin.save")}
        </button>
      </form>
    {/if}
  </fieldset>
</div>

<style>
  .settings { height: 100%; overflow: auto; background: var(--canvas); }
  nav { display: flex; position: sticky; top: 0; background: var(--surface-muted); border-bottom: 1px solid var(--border); height: 44px; padding: 0 10px; }
  nav button { background: transparent; border: none; color: var(--text-muted); padding: 0 12px; cursor: pointer; }
  nav button:hover { background: var(--control-hover); }
  nav button[aria-pressed=true] { box-shadow: inset 0 -3px var(--accent); color: var(--text-strong); font-weight: 600; }
  fieldset { margin: 0; padding: 12px; border: 0; min-width: 0; display: grid; gap: 12px; }
  section, form { display: grid; gap: 12px; background: var(--surface); padding: 14px; border: 1px solid var(--border); border-radius: 6px; }
  label, .row { display: grid; grid-template-columns: 32% minmax(0, 1fr); gap: 10px; align-items: center; }
  form > button { justify-self: end; }
  .colors, .secret { display: flex; gap: 10px; align-items: center; }
  .swatch { width: 26px; height: 26px; background: var(--swatch); color: var(--on-accent); border: none; border-radius: 50%; display: grid; place-content: center; cursor: pointer; }
  .swatch[aria-pressed=true] { outline: 2px solid var(--accent); outline-offset: 2px; }
  code { user-select: all; overflow-wrap: anywhere; }
  h2 { color: var(--text-strong); font-size: 15px; margin: 0; }
  span { color: var(--text-muted); }
  [role=status], [role=alert] { padding: 8px 16px; background: var(--accent-subtle); }
  [role=alert] { background: var(--danger-soft); color: var(--danger); }
</style>
