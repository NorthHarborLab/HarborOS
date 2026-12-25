<script lang="ts">
  import { untrack } from "svelte";
  import { copyTextSafe, formatDesktopDateTime, sha256Hex } from "@harbor/app-sdk";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, Switch, type DataGridColumn } from "@harbor/ui";
  import {
    Bell,
    Check,
    Copy,
    Laptop,
    LockKeyhole,
    RefreshCw,
    ShieldCheck,
    Trash2,
    Upload,
    UserRound,
  } from "@lucide/svelte";
  import {
    HarborApiError,
    kernelApi,
    type AuthMeDto,
    type ProfileResponseDto,
    type SessionItemDto,
  } from "../core/api";
  import { desktopStorage } from "../core/browserStorage/storageCoordinator.svelte";
  import { LOCK_VERIFIER_KEY, APPEARANCE_APP_ID } from "../core/desktop/appearance";

  interface Props {
    me: AuthMeDto;
    onUserUpdated: (updated: AuthMeDto) => void;
    onAvatarChanged?: () => void;
  }

  let { me, onUserUpdated, onAvatarChanged }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");

  type Section = "profile" | "security" | "sessions" | "notifications";
  let section = $state<Section>("profile");
  let busy = $state(false);
  let notice = $state("");
  let error = $state("");
  let copied = $state(false);

  // Profile fields
  let profile = $state.raw<ProfileResponseDto | null>(null);
  let displayName = $state("");
  let email = $state("");
  let phone = $state("");
  let birthday = $state("");
  let avatarVersion = $state(0);
  let avatarEl: HTMLInputElement | undefined = $state();

  // Notification policy
  let notifInfo = $state(true);
  let notifWarn = $state(true);
  let notifCrit = $state(true);
  let notifDesktop = $state(true);

  // Security fields
  let currentPassword = $state("");
  let newPassword = $state("");
  let totpSecret = $state("");
  let totpCode = $state("");
  let disablePwd = $state("");
  let lockPin = $state("");

  // Sessions
  let sessions = $state.raw<SessionItemDto[]>([]);
  const hasLockPin = $derived(
    Boolean(desktopStorage.readJson<string | null>(APPEARANCE_APP_ID, LOCK_VERIFIER_KEY, null)),
  );

  const sessionColumns = $derived<DataGridColumn<SessionItemDto>[]>([
    { key: "clientIp", title: en ? "Client IP" : "来源 IP", width: "145px" },
    { key: "userAgent", title: en ? "Browser / Device" : "浏览器与设备" },
    {
      key: "createdAtMs",
      title: en ? "Signed In" : "登录时间",
      width: "166px",
      render: (r) => formatDesktopDateTime(r.createdAtMs, harborEnv.locale, harborEnv.timeZoneId),
    },
    {
      key: "isCurrent",
      title: en ? "State" : "状态",
      width: "90px",
      render: (r) => (r.isCurrent ? (en ? "Current" : "当前会话") : (en ? "Active" : "有效")),
    },
  ]);

  async function run(action: () => Promise<void>, doneText: string) {
    if (busy) return;
    busy = true;
    error = "";
    notice = "";
    try {
      await action();
      notice = doneText;
    } catch (err) {
      error = err instanceof HarborApiError ? err.message : (en ? "Operation failed" : "操作失败");
    } finally {
      busy = false;
    }
  }

  async function loadProfile() {
    try {
      const p = await kernelApi.getProfile();
      profile = p;
      displayName = p.displayName;
      email = p.email ?? "";
      phone = p.phone ?? "";
      birthday = p.birthday ?? "";
      if (p.notificationPolicyJson) {
        try {
          const parsed = JSON.parse(p.notificationPolicyJson) as Record<string, boolean>;
          notifInfo = parsed.info !== false;
          notifWarn = parsed.warning !== false;
          notifCrit = parsed.critical !== false;
          notifDesktop = parsed.desktopToast !== false;
        } catch {
          // Keep defaults
        }
      }
    } catch (err) {
      error = err instanceof Error ? err.message : "";
    }
  }

  async function loadSessions() {
    try {
      sessions = await kernelApi.listSessions();
    } catch (err) {
      error = err instanceof Error ? err.message : "";
    }
  }

  $effect(() => {
    untrack(() => {
      void loadProfile();
      void loadSessions();
    });
  });

  async function saveProfile() {
    await run(async () => {
      const policy = JSON.stringify({
        info: notifInfo,
        warning: notifWarn,
        critical: notifCrit,
        desktopToast: notifDesktop,
      });
      await kernelApi.updateProfile({
        displayName: displayName.trim() || me.displayName,
        email: email.trim() || null,
        phone: phone.trim() || null,
        birthday: birthday.trim() || null,
        notificationPolicyJson: policy,
      });
      await loadProfile();
      const fresh = await kernelApi.getMe();
      onUserUpdated(fresh);
    }, en ? "Profile saved." : "个人资料已保存。");
  }

  async function handleAvatarUpload(files: FileList | null) {
    const file = files?.[0];
    if (!file) return;
    if (file.type !== "image/png" && file.type !== "image/jpeg") {
      error = en ? "Only PNG or JPEG images are supported." : "仅支持 PNG 或 JPEG 图片。";
      return;
    }
    if (file.size > 2 * 1024 * 1024) {
      error = en ? "Avatar must be smaller than 2 MB." : "头像不能超过 2 MB。";
      return;
    }
    await run(async () => {
      const buf = new Uint8Array(await file.arrayBuffer());
      let bin = "";
      for (let i = 0; i < buf.length; i += 0x8000) {
        bin += String.fromCharCode(...buf.subarray(i, i + 0x8000));
      }
      await kernelApi.uploadAvatar(file.type as "image/png" | "image/jpeg", btoa(bin));
      avatarVersion += 1;
      await loadProfile();
      onAvatarChanged?.();
    }, en ? "Avatar updated." : "头像已更新。");
  }

  async function removeAvatar() {
    await run(async () => {
      await kernelApi.deleteAvatar();
      avatarVersion += 1;
      await loadProfile();
      onAvatarChanged?.();
    }, en ? "Avatar removed." : "头像已移除。");
  }

  async function changePassword() {
    await run(async () => {
      await kernelApi.changePassword({ currentPassword, newPassword });
      currentPassword = "";
      newPassword = "";
    }, en ? "Password updated. Other sessions revoked." : "密码已修改，其余会话已注销。");
  }

  async function revokeSudo() {
    await run(async () => {
      await kernelApi.revokeSudo();
      const updated = await kernelApi.getMe();
      onUserUpdated(updated);
    }, en ? "Sudo session revoked." : "已退出当前会话 Sudo 提权。");
  }

  async function saveLockPin() {
    await run(async () => {
      const hash = lockPin.trim() ? sha256Hex(`harbor-pin:${me.id}:${lockPin.trim()}`) : null;
      await desktopStorage.writeJson(APPEARANCE_APP_ID, LOCK_VERIFIER_KEY, hash);
      lockPin = "";
    }, en ? "Screen lock PIN updated and synced." : "锁屏密码已更新并实时同步到服务器。");
  }
</script>

<div class="profile-shell">
  <aside class="pf-nav">
    <div class="pf-badge">
      <div class="pf-avatar">
        {#if profile?.hasAvatar}
          <img src={`/api/auth/avatar?v=${avatarVersion}`} alt={me.displayName} />
        {:else}
          <span>{me.displayName.slice(0, 1).toUpperCase()}</span>
        {/if}
      </div>
      <strong>{me.displayName}</strong>
      <small>@{me.username}</small>
    </div>

    <button type="button" class={["nav-btn", { active: section === "profile" }]} onclick={() => (section = "profile")}>
      <UserRound size={16} /><span>{en ? "Personal Profile" : "个人资料"}</span>
    </button>
    <button type="button" class={["nav-btn", { active: section === "security" }]} onclick={() => (section = "security")}>
      <ShieldCheck size={16} /><span>{en ? "Account Security" : "账号安全"}</span>
    </button>
    <button type="button" class={["nav-btn", { active: section === "sessions" }]} onclick={() => { section = "sessions"; void loadSessions(); }}>
      <Laptop size={16} /><span>{en ? "Active Sessions" : "会话管理"}</span>
    </button>
    <button type="button" class={["nav-btn", { active: section === "notifications" }]} onclick={() => (section = "notifications")}>
      <Bell size={16} /><span>{en ? "Notifications" : "通知偏好"}</span>
    </button>
  </aside>

  <main class="pf-main">
    {#if error}<div class="banner err" role="alert">{error}</div>{/if}
    {#if notice}<div class="banner ok" role="status">{notice}</div>{/if}

    {#if section === "profile"}
      <section class="card">
        <header class="card-head">
          <h2>{en ? "Personal Profile" : "个人资料"}</h2>
          <div class="avatar-actions">
            <button type="button" class="button" onclick={() => avatarEl?.click()}>
              <Upload size={14} />{en ? "Upload Avatar" : "上传头像"}
            </button>
            {#if profile?.hasAvatar}
              <button type="button" class="button" onclick={() => void removeAvatar()}>
                <Trash2 size={14} />{en ? "Remove" : "移除头像"}
              </button>
            {/if}
            <input bind:this={avatarEl} type="file" accept="image/png,image/jpeg" class="hidden" onchange={(e) => void handleAvatarUpload((e.currentTarget as HTMLInputElement).files)} />
          </div>
        </header>
        <div class="grid-2">
          <label class="field"><span>{en ? "Display Name" : "显示名称"}</span><input type="text" bind:value={displayName} /></label>
          <label class="field"><span>{en ? "Username" : "用户名"}</span><input type="text" value={me.username} readonly /></label>
          <label class="field"><span>{en ? "Email" : "电子邮箱"}</span><input type="email" bind:value={email} placeholder="name@example.com" /></label>
          <label class="field"><span>{en ? "Phone" : "联系电话"}</span><input type="tel" bind:value={phone} /></label>
          <label class="field"><span>{en ? "Birthday" : "生日"}</span><input type="date" bind:value={birthday} /></label>
          <label class="field"><span>{en ? "Linux UID" : "宿主机 UID"}</span><input type="text" value={me.linuxUid ?? "—"} readonly /></label>
        </div>
        <footer class="card-foot">
          <button type="button" class="button primary" disabled={busy} onclick={() => void saveProfile()}>
            {en ? "Save Profile" : "保存资料"}
          </button>
        </footer>
      </section>
    {:else if section === "security"}
      <section class="card">
        <h2>{en ? "Change Password" : "修改登录密码"}</h2>
        <div class="grid-2">
          <label class="field"><span>{en ? "Current Password" : "当前密码"}</span><input type="password" bind:value={currentPassword} /></label>
          <label class="field"><span>{en ? "New Password" : "新密码"}</span><input type="password" bind:value={newPassword} /></label>
        </div>
        <footer class="card-foot">
          <button type="button" class="button primary" disabled={busy || !currentPassword || newPassword.length < 8} onclick={() => void changePassword()}>
            {en ? "Update Password" : "更新密码"}
          </button>
        </footer>
      </section>

      <section class="card">
        <h2>{en ? "Two-Factor Authentication (TOTP)" : "双因素动态口令 (TOTP)"}</h2>
        {#if me.totpEnabled}
          <p class="desc">{en ? "Authenticator app is currently enabled." : "当前已启用动态口令保护。"}</p>
          <div class="inline-row">
            <input type="password" bind:value={disablePwd} placeholder={en ? "Enter password to disable" : "输入登录密码以停用"} />
            <button type="button" class="button danger" disabled={busy || !disablePwd} onclick={() => void run(async () => { const u = await kernelApi.disableTotp(disablePwd); disablePwd = ""; onUserUpdated(u); }, en ? "TOTP disabled." : "已停用 TOTP。")}>
              {en ? "Disable" : "停用"}
            </button>
          </div>
        {:else if !totpSecret}
          <button type="button" class="button" disabled={busy} onclick={() => void run(async () => { const s = await kernelApi.setupTotp(); totpSecret = s.secretBase32; }, en ? "Scan or copy the key below." : "请将下方密钥导入认证器并输入验证码。")}>
            {en ? "Configure TOTP" : "绑定动态口令"}
          </button>
        {:else}
          <div class="secret-row">
            <code>{totpSecret}</code>
            <button type="button" class="button" onclick={async () => { copied = await copyTextSafe(totpSecret); }}>
              {#if copied}<Check size={14} />{:else}<Copy size={14} />{/if}
              {copied ? (en ? "Copied" : "已复制") : (en ? "Copy" : "复制")}
            </button>
          </div>
          <div class="inline-row">
            <input type="text" bind:value={totpCode} placeholder={en ? "6-digit code" : "输入 6 位验证码"} maxlength="6" />
            <button type="button" class="button primary" disabled={busy || totpCode.length < 6} onclick={() => void run(async () => { const u = await kernelApi.enableTotp(totpCode); totpSecret = ""; totpCode = ""; onUserUpdated(u); }, en ? "TOTP enabled." : "动态口令已启用。")}>
              {en ? "Verify & Enable" : "确认启用"}
            </button>
          </div>
        {/if}
      </section>

      <section class="card">
        <div class="split-row">
          <div>
            <h2><LockKeyhole size={15} /> {en ? "Screen Lock Password" : "桌面锁屏密码"}</h2>
            <p class="desc">
              {hasLockPin
                ? (en ? "Configured and synced across browsers." : "已设置锁屏密码，并已加密同步到服务器。")
                : (en ? "No screen lock password set yet." : "尚未设置独立锁屏密码。")}
            </p>
          </div>
          <div class="inline-row">
            <input type="password" bind:value={lockPin} placeholder={en ? "New PIN (empty clears)" : "新锁屏密码（留空清除）"} />
            <button type="button" class="button" disabled={busy} onclick={() => void saveLockPin()}>{en ? "Save" : "保存"}</button>
          </div>
        </div>
      </section>

      {#if me.allowSudo}
        <section class="card">
          <div class="split-row">
            <div>
              <h2>{en ? "Sudo Elevation Status" : "Sudo 提权状态"}</h2>
              <p class="desc">{me.sudoActive ? (en ? "Elevated for privileged host operations." : "当前会话处于 Sudo 提权状态。") : (en ? "Standard session mode." : "当前为普通会话模式。")}</p>
            </div>
            {#if me.sudoActive}
              <button type="button" class="button danger" disabled={busy} onclick={() => void revokeSudo()}>
                {en ? "Revoke Sudo" : "立即退出提权"}
              </button>
            {/if}
          </div>
        </section>
      {/if}
    {:else if section === "sessions"}
      <section class="sessions-pane">
        <header class="card-head">
          <h2>{en ? "Active Sessions" : "当前账号有效会话"}</h2>
          <button type="button" class="button" onclick={() => void loadSessions()}>
            <RefreshCw size={14} />{en ? "Refresh" : "刷新"}
          </button>
        </header>
        <div class="grid-box">
          <DataGrid rows={sessions} columns={sessionColumns} rowKey={(r) => r.id} actionsTitle={en ? "Action" : "操作"} actionsWidth="96px">
            {#snippet actions(row)}
              {#if !row.isCurrent}
                <button class="table-row-action danger" onclick={() => void run(async () => { await kernelApi.revokeSession(row.id); await loadSessions(); }, en ? "Session revoked." : "已注销该会话。")}>
                  {en ? "Revoke" : "注销"}
                </button>
              {:else}
                <span class="cur-pill">{en ? "Current" : "本机"}</span>
              {/if}
            {/snippet}
          </DataGrid>
        </div>
      </section>
    {:else}
      <section class="card">
        <h2>{en ? "Notification Preferences" : "个人通知偏好"}</h2>
        <div class="toggles">
          <Switch bind:checked={notifInfo} label={en ? "Receive Info notifications" : "接收常规信息通知 (Info)"} />
          <Switch bind:checked={notifWarn} label={en ? "Receive Warning notifications" : "接收警告通知 (Warning)"} />
          <Switch bind:checked={notifCrit} label={en ? "Receive Critical alerts" : "接收严重告警 (Critical)"} />
          <Switch bind:checked={notifDesktop} label={en ? "Show desktop toast popups" : "弹出桌面右上/右下角通知卡片"} />
        </div>
        <footer class="card-foot">
          <button type="button" class="button primary" disabled={busy} onclick={() => void saveProfile()}>
            {en ? "Save Preferences" : "保存通知偏好"}
          </button>
        </footer>
      </section>
    {/if}
  </main>
</div>

<style>
  .profile-shell {
    display: grid;
    grid-template-columns: 204px minmax(0, 1fr);
    height: 100%;
    background: var(--canvas);
  }

  .pf-nav {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 16px 10px;
    background: var(--surface-muted);
    border-right: 1px solid var(--border);
  }

  .pf-badge {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 4px;
    padding: 8px 0 14px;
    margin-bottom: 6px;
    border-bottom: 1px solid var(--border);
  }

  .pf-avatar {
    display: flex;
    align-items: center;
    justify-content: center;
    width: 60px;
    height: 60px;
    border-radius: 50%;
    background: var(--accent);
    color: var(--on-accent);
    font-size: 22px;
    font-weight: 600;
    overflow: hidden;
  }

  .pf-avatar img { width: 100%; height: 100%; object-fit: cover; }
  .pf-badge strong { font-size: 14px; color: var(--text-strong); }
  .pf-badge small { font-size: 11px; color: var(--text-subtle); font-family: var(--font-mono); }

  .nav-btn {
    display: flex;
    align-items: center;
    gap: 10px;
    height: 36px;
    padding: 0 12px;
    border: none;
    border-radius: 6px;
    background: transparent;
    color: var(--text);
    font-size: 13px;
    text-align: left;
    cursor: pointer;
  }

  .nav-btn:hover { background: var(--control-hover); }
  .nav-btn.active { background: var(--accent-soft); color: var(--accent); font-weight: 500; }

  .pf-main {
    display: flex;
    flex-direction: column;
    gap: 14px;
    padding: 18px 22px;
    overflow-y: auto;
  }

  .banner { padding: 9px 12px; border-radius: 6px; font-size: 13px; }
  .banner.err { background: var(--danger-soft); color: var(--danger); }
  .banner.ok { background: var(--success-soft); color: var(--success); }

  .card {
    display: grid;
    gap: 14px;
    padding: 16px 18px;
    background: var(--surface);
    border: 1px solid var(--border);
    border-radius: 8px;
  }

  .card h2 { display: flex; align-items: center; gap: 7px; margin: 0; font-size: 15px; color: var(--text-strong); }
  .card-head { display: flex; align-items: center; justify-content: space-between; gap: 10px; }
  .avatar-actions { display: flex; gap: 8px; }
  .hidden { display: none; }
  .grid-2 { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
  .field { display: grid; gap: 5px; font-size: 12px; color: var(--text-muted); }
  .card-foot { display: flex; justify-content: flex-end; }
  .desc { margin: 0; font-size: 12px; color: var(--text-muted); }
  .inline-row { display: flex; gap: 8px; align-items: center; }
  .secret-row { display: flex; align-items: center; gap: 10px; }
  .secret-row code { padding: 6px 10px; border-radius: 5px; background: var(--surface-subtle); font-family: var(--font-mono); font-size: 13px; }
  .split-row { display: flex; align-items: center; justify-content: space-between; gap: 14px; flex-wrap: wrap; }
  .toggles { display: grid; gap: 12px; }
  .sessions-pane { display: flex; flex-direction: column; gap: 10px; height: 100%; min-height: 280px; }
  .grid-box { flex: 1; min-height: 0; }
  .cur-pill { font-size: 11px; color: var(--success); }
</style>
