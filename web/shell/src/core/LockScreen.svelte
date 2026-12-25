<script lang="ts">
  import { formatDesktopClock, sha256Hex } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { Lock } from "@lucide/svelte";
  import type { AuthMeDto } from "./api";
  import { desktopStorage } from "./storage.svelte";
  import { t } from "../i18n/messages";

  interface Props {
    me: AuthMeDto;
    nowMs: number;
    onunlock: () => void;
  }

  let { me, nowMs, onunlock }: Props = $props();

  let pin = $state("");
  let errorMsg = $state("");

  const clock = $derived(formatDesktopClock(nowMs, harborEnv.locale, harborEnv.timeZoneId));
  const savedHash = $derived(desktopStorage.readJson<string | null>("shell", "lockPinHash", null));

  function handleUnlock(e: SubmitEvent) {
    e.preventDefault();
    if (!savedHash) {
      onunlock();
      return;
    }
    const candidate = sha256Hex(`harbor-pin:${me.id}:${pin}`);
    if (candidate === savedHash) {
      pin = "";
      errorMsg = "";
      onunlock();
    } else {
      errorMsg = t("desktop.lock.invalidPin");
    }
  }
</script>

<div class="lock-overlay acrylic">
  <div class="lock-clock tabular-nums">
    <div class="clock-time">{clock.time}</div>
    <div class="clock-date">{clock.date}</div>
  </div>

  <form class="lock-card" onsubmit={handleUnlock}>
    <div class="avatar-ring">
      <Lock size={20} />
    </div>
    <div class="user-name">{me.displayName}</div>

    {#if savedHash}
      <input
        type="password"
        placeholder={t("desktop.lock.pinPlaceholder")}
        bind:value={pin}
      />
    {/if}

    {#if errorMsg}
      <div class="lock-err">{errorMsg}</div>
    {/if}

    <button type="submit" class="button primary unlock-btn">
      {t("desktop.lock.unlock")}
    </button>
  </form>
</div>

<style>
  .lock-overlay {
    position: fixed;
    inset: 0;
    z-index: 5000;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 36px;
  }

  .lock-clock {
    text-align: center;
  }

  .clock-time {
    font-size: clamp(48px, 6vw, 72px);
    line-height: 1;
    font-weight: 600;
    color: var(--text-strong);
  }

  .clock-date {
    margin-top: 10px;
    font-size: 15px;
    color: var(--text-muted);
  }

  .lock-card {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 12px;
    width: min(320px, 90vw);
    padding: 24px;
    background: var(--surface-elevated);
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    box-shadow: var(--shadow-elevated);
  }

  .avatar-ring {
    display: flex;
    align-items: center;
    justify-content: center;
    width: 48px;
    height: 48px;
    border-radius: 50%;
    background: var(--accent-soft);
    color: var(--accent);
  }

  .user-name {
    font-size: 16px;
    font-weight: 600;
    color: var(--text-strong);
  }

  .lock-err {
    font-size: 12px;
    color: var(--danger);
  }

  .unlock-btn {
    width: 100%;
  }
</style>
