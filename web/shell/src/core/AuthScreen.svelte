<script lang="ts">
  import { BUILTIN_LOCALES } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { fluentEnter } from "@harbor/ui";
  import { Globe, Moon, ShieldAlert, Sun } from "@lucide/svelte";
  import { HarborApiError, kernelApi, type AuthMeDto, type DesktopConfigDto } from "./api";
  import { t } from "../i18n/messages";

  interface Props {
    initialized: boolean;
    config: DesktopConfigDto | null;
    onAuthenticated: (me: AuthMeDto) => void;
  }

  let { initialized, config, onAuthenticated }: Props = $props();

  let username = $state("admin");
  let displayName = $state("Administrator");
  let password = $state("");
  let totpCode = $state("");
  let needsTotp = $state(false);
  let submitting = $state(false);
  let errorMsg = $state("");

  const isPlainHttpIp = $derived(
    typeof window !== "undefined" && !window.isSecureContext && !(config?.isHttps ?? false),
  );

  async function handleSubmit(event: SubmitEvent) {
    event.preventDefault();
    if (submitting) return;
    errorMsg = "";
    submitting = true;

    try {
      let me: AuthMeDto;
      if (!initialized) {
        me = await kernelApi.bootstrapAdmin({
          username: username.trim(),
          displayName: displayName.trim() || username.trim(),
          password,
          preferredLocale: harborEnv.locale,
          timeZoneId: harborEnv.timeZoneId,
        });
      } else {
        me = await kernelApi.login({
          username: username.trim(),
          password,
          totpCode: needsTotp ? totpCode.trim() : undefined,
        });
      }
      harborEnv.setLocale(me.preferredLocale);
      harborEnv.setTimeZone(me.timeZoneId);
      onAuthenticated(me);
    } catch (err) {
      if (err instanceof HarborApiError && err.code === "mfa_totp_required") {
        needsTotp = true;
        errorMsg = err.message;
      } else if (err instanceof Error) {
        errorMsg = err.message;
      } else {
        errorMsg = "Authentication failed";
      }
    } finally {
      submitting = false;
    }
  }
</script>

<main class="auth-stage">
  <div class="auth-topbar">
    <div class="brand-chip">
      <span class="brand-dot"></span>
      <strong>{t("os.title")}</strong>
      <span class="version-tag tabular-nums">v{config?.version ?? "0.1.0"}</span>
    </div>

    <div class="topbar-actions">
      <div class="locale-pill" role="group" aria-label="Language">
        <Globe size={14} />
        {#each BUILTIN_LOCALES as loc (loc.code)}
          <button
            type="button"
            class={["loc-btn", { active: harborEnv.locale === loc.code }]}
            onclick={() => harborEnv.setLocale(loc.code)}
          >
            {loc.shortLabel}
          </button>
        {/each}
      </div>

      <button
        type="button"
        class="button icon-btn"
        onclick={() => harborEnv.setTheme(harborEnv.theme === "dark" ? "light" : "dark")}
        aria-label="Toggle theme"
      >
        {#if harborEnv.theme === "dark"}
          <Sun size={15} />
        {:else}
          <Moon size={15} />
        {/if}
      </button>
    </div>
  </div>

  <section class="auth-card acrylic" {@attach fluentEnter({ y: 14, duration: 0.22 })}>
    <header class="auth-header">
      <h1>{initialized ? t("auth.login.title") : t("auth.bootstrap.title")}</h1>
      <p>{initialized ? t("auth.login.desc") : t("auth.bootstrap.desc")}</p>
    </header>

    {#if isPlainHttpIp}
      <div class="http-notice">
        <ShieldAlert size={15} />
        <span>{t("auth.httpWarning")}</span>
      </div>
    {/if}

    {#if errorMsg}
      <div class="error-banner" role="alert">{errorMsg}</div>
    {/if}

    <form class="auth-form" onsubmit={handleSubmit}>
      <label class="field">
        <span>{t("auth.username")}</span>
        <input
          type="text"
          name="username"
          autocomplete="username"
          required
          minlength="2"
          bind:value={username}
          disabled={submitting}
        />
      </label>

      {#if !initialized}
        <label class="field">
          <span>{t("auth.displayName")}</span>
          <input
            type="text"
            name="displayName"
            required
            bind:value={displayName}
            disabled={submitting}
          />
        </label>
      {/if}

      <label class="field">
        <span>{t("auth.password")}</span>
        <input
          type="password"
          name="password"
          autocomplete={initialized ? "current-password" : "new-password"}
          required
          minlength={initialized ? 1 : 8}
          bind:value={password}
          disabled={submitting}
        />
      </label>

      {#if initialized && needsTotp}
        <label class="field">
          <span>{t("auth.totpCode")}</span>
          <input
            type="text"
            name="totpCode"
            inputmode="numeric"
            pattern="[0-9]*"
            maxlength="6"
            placeholder={t("auth.totpPlaceholder")}
            required
            bind:value={totpCode}
            disabled={submitting}
          />
        </label>
      {/if}

      <button type="submit" class="button primary submit-btn" disabled={submitting}>
        {#if submitting}
          {t("auth.submitting")}
        {:else if initialized}
          {t("auth.submit.login")}
        {:else}
          {t("auth.submit.bootstrap")}
        {/if}
      </button>
    </form>
  </section>
</main>

<style>
  .auth-stage {
    position: relative;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    width: 100vw;
    height: 100vh;
    padding: 24px;
    background:
      radial-gradient(circle at 18% 20%, var(--accent-soft), transparent 46%),
      radial-gradient(circle at 82% 78%, var(--accent-subtle), transparent 48%),
      var(--canvas);
  }

  .auth-topbar {
    position: fixed;
    top: 0;
    left: 0;
    right: 0;
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 52px;
    padding: 0 20px;
  }

  .brand-chip {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    font-size: 14px;
    color: var(--text-strong);
  }

  .brand-dot {
    width: 10px;
    height: 10px;
    border-radius: 3px;
    background: var(--accent);
  }

  .version-tag {
    font-size: 12px;
    color: var(--text-subtle);
  }

  .topbar-actions {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .locale-pill {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    height: 32px;
    padding: 0 8px;
    background: var(--surface);
    border: 1px solid var(--border-strong);
    border-radius: 4px;
    color: var(--text-muted);
  }

  .loc-btn {
    height: 22px;
    padding: 0 8px;
    font-size: 12px;
    font-weight: 500;
    background: transparent;
    border: none;
    border-radius: 3px;
    color: var(--text);
    cursor: pointer;
  }

  .loc-btn.active {
    background: var(--accent);
    color: var(--on-accent);
  }

  .icon-btn {
    width: 34px;
    padding: 0;
  }

  .auth-card {
    width: min(410px, 100%);
    padding: 28px;
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
  }

  .auth-header h1 {
    margin: 0 0 6px 0;
    font-size: 20px;
    line-height: 28px;
    font-weight: 600;
    color: var(--text-strong);
  }

  .auth-header p {
    margin: 0 0 18px 0;
    font-size: 13px;
    color: var(--text-muted);
  }

  .http-notice {
    display: flex;
    align-items: flex-start;
    gap: 8px;
    margin-bottom: 14px;
    padding: 8px 10px;
    font-size: 12px;
    line-height: 16px;
    color: var(--text-muted);
    background: var(--surface-muted);
    border: 1px solid var(--border);
    border-radius: 4px;
  }

  .error-banner {
    margin-bottom: 14px;
    padding: 8px 12px;
    font-size: 13px;
    color: var(--danger);
    background: var(--danger-soft);
    border: 1px solid var(--danger);
    border-radius: 4px;
  }

  .auth-form {
    display: flex;
    flex-direction: column;
    gap: 14px;
  }

  .field {
    display: flex;
    flex-direction: column;
    gap: 5px;
  }

  .field > span {
    font-size: 13px;
    font-weight: 500;
    color: var(--text);
  }

  .submit-btn {
    width: 100%;
    min-height: 36px;
    margin-top: 4px;
  }
</style>
