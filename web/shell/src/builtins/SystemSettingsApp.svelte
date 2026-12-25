<script lang="ts">
  import { untrack } from "svelte";
  import { BUILTIN_LOCALES, formatDesktopDateTime, type MotionLevel, type ThemePreference } from "@harbor/app-sdk";
  import { ACCENT_PRESETS, harborEnv } from "@harbor/app-sdk/svelte";
  import { DataGrid, Switch, type DataGridColumn } from "@harbor/ui";
  import {
    Database,
    HardDrive,
    Palette,
    RefreshCw,
    RotateCcw,
    SlidersHorizontal,
    Sparkles,
    Trash2,
  } from "@lucide/svelte";
  import { HarborApiError, kernelApi, type AuthMeDto, type SystemSettingsDto } from "../core/api";
  import { desktopStorage, type AppStorageUsageRow } from "../core/browserStorage/storageCoordinator.svelte";
  import {
    WALLPAPER_PRESETS,
    type DesktopAppearanceSettings,
  } from "../core/desktop/appearance";

  interface Props {
    me: AuthMeDto;
    appearance: DesktopAppearanceSettings;
    onAppearanceChange: (next: DesktopAppearanceSettings) => void;
    onUserUpdated: (updated: AuthMeDto) => void;
    onOpenGridSettings: () => void;
  }

  let { me, appearance, onAppearanceChange, onUserUpdated, onOpenGridSettings }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");

  type Tab = "personalization" | "parameters" | "storage";
  let tab = $state<Tab>("personalization");
  let busy = $state(false);
  let error = $state("");
  let notice = $state("");

  // System parameters
  let sys = $state<SystemSettingsDto>({
    sessionDurationHours: 168,
    sudoElevationTtlMinutes: 15,
    requireMfaForSudo: false,
    loginFailureLimit: 5,
    loginLockMinutes: 15,
    passwordMinLength: 8,
    auditRetentionDays: 90,
    defaultLocale: "zh-CN",
    defaultTimeZoneId: "Asia/Shanghai",
    packageIdleTimeoutSeconds: 300,
  });

  const zones = ["Asia/Shanghai", "UTC", "America/New_York", "Europe/London", "Asia/Tokyo", "system"];
  const usageRows = $derived<AppStorageUsageRow[]>(desktopStorage.inspectUsage());
  const usageColumns = $derived<DataGridColumn<AppStorageUsageRow>[]>([
    { key: "appId", title: en ? "Namespace / App" : "应用命名空间" },
    { key: "count", title: en ? "Keys" : "条目数", width: "90px", align: "right" },
    {
      key: "bytes",
      title: en ? "Size" : "占用大小",
      width: "120px",
      align: "right",
      render: (r) => (r.bytes < 1024 ? `${r.bytes} B` : `${(r.bytes / 1024).toFixed(1)} KiB`),
    },
  ]);

  async function loadSystemSettings() {
    try {
      sys = await kernelApi.getSystemSettings();
    } catch (err) {
      error = err instanceof Error ? err.message : "";
    }
  }

  $effect(() => {
    untrack(() => void loadSystemSettings());
  });

  function patchAppearance(patch: Partial<DesktopAppearanceSettings>) {
    onAppearanceChange({ ...appearance, ...patch });
  }

  async function setLocale(code: "zh-CN" | "en-US") {
    harborEnv.setLocale(code);
    try {
      const updated = await kernelApi.updatePreferences({
        displayName: me.displayName,
        preferredLocale: code,
        timeZoneId: harborEnv.timeZoneId,
      });
      onUserUpdated(updated);
    } catch {
      // Keep client switch active
    }
  }

  async function setTimeZone(tz: string) {
    harborEnv.setTimeZone(tz);
    try {
      const updated = await kernelApi.updatePreferences({
        displayName: me.displayName,
        preferredLocale: harborEnv.locale,
        timeZoneId: tz,
      });
      onUserUpdated(updated);
    } catch {
      // Non-fatal
    }
  }

  async function saveSystemParams() {
    if (busy) return;
    busy = true;
    error = "";
    notice = "";
    try {
      sys = await kernelApi.updateSystemSettings(sys);
      notice = en ? "System parameters saved." : "系统参数已保存。";
    } catch (err) {
      error = err instanceof HarborApiError ? err.message : (en ? "Save failed (requires Sudo)." : "保存失败（需要管理员 Sudo 提权）。");
    } finally {
      busy = false;
    }
  }

  const motionModes: ReadonlyArray<{ id: MotionLevel; zh: string; en: string; descZh: string; descEn: string }> = [
    { id: "full", zh: "完整动效", en: "Full Motion", descZh: "窗口展开收起、贴靠形变、开始菜单与通知滑入", descEn: "Window open/close, snap morph, start menu & toast animations" },
    { id: "reduced", zh: "降低动画", en: "Reduced Motion", descZh: "保留柔和淡入淡出并缩短时长，减少缩放位移", descEn: "Subtle shorter fades with minimal scale/movement" },
    { id: "off", zh: "关闭动画", en: "Off", descZh: "所有界面切换立即响应，最低 GPU 占用", descEn: "Instant transitions for minimum GPU usage" },
  ];

  const themeOptions: ReadonlyArray<{ id: ThemePreference; zh: string; en: string }> = [
    { id: "light", zh: "浅色", en: "Light" },
    { id: "dark", zh: "暗色", en: "Dark" },
    { id: "system", zh: "跟随系统", en: "System" },
  ];
</script>

<div class="settings-shell">
  <aside class="st-nav">
    <button type="button" class={["nav-btn", { active: tab === "personalization" }]} onclick={() => { tab = "personalization"; error = notice = ""; }}>
      <Palette size={16} /><span>{en ? "Personalization" : "桌面个性化"}</span>
    </button>
    <button type="button" class={["nav-btn", { active: tab === "parameters" }]} onclick={() => { tab = "parameters"; error = notice = ""; void loadSystemSettings(); }}>
      <SlidersHorizontal size={16} /><span>{en ? "System Parameters" : "系统参数配置"}</span>
    </button>
    <button type="button" class={["nav-btn", { active: tab === "storage" }]} onclick={() => { tab = "storage"; error = notice = ""; }}>
      <Database size={16} /><span>{en ? "Cache & Sync" : "缓存与同步"}</span>
    </button>
  </aside>

  <main class="st-main">
    {#if error}<div class="banner err" role="alert">{error}</div>{/if}
    {#if notice}<div class="banner ok" role="status">{notice}</div>{/if}

    {#if tab === "personalization"}
      <section class="card">
        <h2>{en ? "Appearance Mode & Accent Color" : "外观模式与主题色"}</h2>
        <p class="desc">{en ? "Changes write immediately to browser cache and sync in real time to the server." : "修改会即时写入浏览器 SQLite 缓存并实时双写同步至服务器，切换浏览器保持一致。"}</p>

        <div class="seg-row">
          {#each themeOptions as opt (opt.id)}
            <button
              type="button"
              class={["seg-btn", { active: appearance.themePreference === opt.id }]}
              onclick={() => patchAppearance({ themePreference: opt.id })}
            >
              {en ? opt.en : opt.zh}
            </button>
          {/each}
        </div>

        <div class="accent-row">
          {#each ACCENT_PRESETS as preset (preset.id)}
            <button
              type="button"
              class={["swatch-btn", { active: !appearance.customAccentColor && appearance.accentPresetId === preset.id }]}
              title={en ? preset.labelEn : preset.labelZh}
              aria-label={en ? preset.labelEn : preset.labelZh}
              onclick={() => patchAppearance({ accentPresetId: preset.id, customAccentColor: null })}
            >
              <span class="swatch-fill" style={`background: ${harborEnv.theme === "dark" ? preset.dark : preset.light};`}></span>
            </button>
          {/each}
          <label class="custom-picker">
            <span>{en ? "Custom" : "自定义"}</span>
            <input
              type="color"
              value={appearance.customAccentColor ?? harborEnv.accentColor}
              oninput={(e) => patchAppearance({ customAccentColor: (e.currentTarget as HTMLInputElement).value })}
            />
          </label>
        </div>
      </section>

      <section class="card">
        <h2>{en ? "Desktop Wallpaper" : "桌面壁纸"}</h2>
        <div class="wp-grid">
          {#each WALLPAPER_PRESETS as wp (wp.id)}
            <button
              type="button"
              class={["wp-card", { selected: appearance.wallpaperId === wp.id }]}
              onclick={() => patchAppearance({ wallpaperId: wp.id })}
            >
              <div class="wp-thumb" style={`background: ${wp.id === "solid" ? appearance.backgroundColor : wp.background};`}></div>
              <span>{en ? wp.nameEn : wp.nameZh}</span>
            </button>
          {/each}
        </div>
        {#if appearance.wallpaperId === "solid"}
          <label class="inline-field">
            <span>{en ? "Background Color" : "纯色背景"}</span>
            <input
              type="color"
              value={appearance.backgroundColor}
              oninput={(e) => patchAppearance({ backgroundColor: (e.currentTarget as HTMLInputElement).value })}
            />
          </label>
        {/if}
      </section>

      <section class="card">
        <h2><Sparkles size={15} /> {en ? "Motion & Animations" : "动效与动画设置"}</h2>
        <div class="motion-grid">
          {#each motionModes as m (m.id)}
            <button
              type="button"
              class={["motion-opt", { selected: appearance.motionLevel === m.id }]}
              onclick={() => patchAppearance({ motionLevel: m.id })}
            >
              <strong>{en ? m.en : m.zh}</strong>
              <span>{en ? m.descEn : m.descZh}</span>
            </button>
          {/each}
        </div>
        <div class="split-row">
          <Switch
            checked={appearance.gpuProfile === "low"}
            label={en ? "Low GPU blur mode (disable acrylic backdrop blur)" : "低性能 GPU 渲染模式（关闭毛玻璃模糊）"}
            onchange={(low) => patchAppearance({ gpuProfile: low ? "low" : "standard" })}
          />
          <button type="button" class="button" onclick={onOpenGridSettings}>
            {en ? "Configure Icon & Grid Size" : "调整桌面图标与网格大小"}
          </button>
        </div>
      </section>

      <section class="card">
        <h2>{en ? "Language & Time Zone" : "语言与显示时区"}</h2>
        <div class="grid-2">
          <label class="field">
            <span>{en ? "Display Language" : "界面语言"}</span>
            <select value={harborEnv.locale} onchange={(e) => void setLocale((e.currentTarget as HTMLSelectElement).value as "zh-CN" | "en-US")}>
              {#each BUILTIN_LOCALES as loc (loc.code)}
                <option value={loc.code}>{loc.nativeName}</option>
              {/each}
            </select>
          </label>
          <label class="field">
            <span>{en ? "Time Zone" : "显示时区"}</span>
            <select value={harborEnv.timeZoneId} onchange={(e) => void setTimeZone((e.currentTarget as HTMLSelectElement).value)}>
              {#each zones as z (z)}
                <option value={z}>{z === "system" ? (en ? "Follow Browser" : "跟随浏览器") : z}</option>
              {/each}
            </select>
          </label>
        </div>
      </section>
    {:else if tab === "parameters"}
      <section class="card tabular-nums">
        <header class="card-head">
          <div>
            <h2>{en ? "OS System Parameters" : "系统全局参数配置"}</h2>
            <p class="desc">{en ? "Requires administrator privileges and active Sudo elevation to save." : "修改系统安全与运行时全局参数需要管理员身份及 Sudo 提权。"}</p>
          </div>
          <button type="button" class="button" onclick={() => void loadSystemSettings()}>
            <RefreshCw size={14} />{en ? "Reload" : "重新读取"}
          </button>
        </header>

        <div class="grid-2">
          <label class="field"><span>{en ? "Session Duration (hours)" : "会话有效期（小时）"}</span><input type="number" min="1" max="8760" bind:value={sys.sessionDurationHours} /></label>
          <label class="field"><span>{en ? "Sudo Elevation TTL (min)" : "Sudo 提权有效期（分钟）"}</span><input type="number" min="1" max="120" bind:value={sys.sudoElevationTtlMinutes} /></label>
          <label class="field"><span>{en ? "Login Failure Limit" : "登录失败锁定阈值"}</span><input type="number" min="1" max="100" bind:value={sys.loginFailureLimit} /></label>
          <label class="field"><span>{en ? "Login Lock Duration (min)" : "登录锁定时长（分钟）"}</span><input type="number" min="1" max="1440" bind:value={sys.loginLockMinutes} /></label>
          <label class="field"><span>{en ? "Min Password Length" : "密码最小长度"}</span><input type="number" min="8" max="128" bind:value={sys.passwordMinLength} /></label>
          <label class="field"><span>{en ? "Audit Retention (days)" : "审计日志保留天数"}</span><input type="number" min="1" max="3650" bind:value={sys.auditRetentionDays} /></label>
          <label class="field"><span>{en ? "Default Locale" : "系统默认语言"}</span><select bind:value={sys.defaultLocale}><option value="zh-CN">简体中文</option><option value="en-US">English</option></select></label>
          <label class="field"><span>{en ? "Package Idle Timeout (sec)" : ".hpkg 进程休眠秒数"}</span><input type="number" min="10" max="86400" bind:value={sys.packageIdleTimeoutSeconds} /></label>
        </div>

        <Switch bind:checked={sys.requireMfaForSudo} label={en ? "Require TOTP MFA for Sudo elevation" : "Sudo 提权强制校验 TOTP 动态口令"} />

        {#if me.isAdmin}
          <footer class="card-foot">
            <button type="button" class="button primary" disabled={busy} onclick={() => void saveSystemParams()}>
              {en ? "Save System Parameters" : "保存系统参数"}
            </button>
          </footer>
        {:else}
          <p class="desc">{en ? "Read-only for non-administrator accounts." : "非管理员账号仅可查看。"}</p>
        {/if}
      </section>
    {:else}
      <section class="card tabular-nums">
        <header class="card-head">
          <div>
            <h2><HardDrive size={16} /> {en ? "Browser SQLite Cache & Real-Time Sync" : "浏览器缓存与实时双写同步"}</h2>
            <p class="desc">{desktopStorage.engineStatus.reason ?? ""}</p>
          </div>
          <div class="btn-row">
            <button type="button" class="button" onclick={() => void desktopStorage.syncFromServer()}>
              <RefreshCw size={14} />{en ? "Pull Server" : "从服务器拉取"}
            </button>
            <button type="button" class="button" onclick={() => void desktopStorage.rebuildLocalFromServer()}>
              <RotateCcw size={14} />{en ? "Rebuild Cache" : "重建本地缓存"}
            </button>
          </div>
        </header>

        <div class="status-pills">
          <div class="pill-box"><span>{en ? "Engine" : "本地引擎"}</span><strong>{desktopStorage.engineStatus.engine}</strong></div>
          <div class="pill-box"><span>{en ? "Sync State" : "同步状态"}</span><strong>{desktopStorage.syncStatus}</strong></div>
          <div class="pill-box"><span>{en ? "Pending" : "待同步队列"}</span><strong>{desktopStorage.pendingCount}</strong></div>
          <div class="pill-box">
            <span>{en ? "Last Synced" : "最近同步"}</span>
            <strong>
              {desktopStorage.lastSyncedAtMs
                ? formatDesktopDateTime(desktopStorage.lastSyncedAtMs, harborEnv.locale, harborEnv.timeZoneId)
                : "—"}
            </strong>
          </div>
        </div>

        <div class="usage-grid">
          <DataGrid rows={usageRows} columns={usageColumns} rowKey={(r) => r.appId} actionsTitle={en ? "Action" : "操作"} actionsWidth="90px">
            {#snippet actions(row)}
              <button class="table-row-action danger" onclick={() => void desktopStorage.clearApp(row.appId)}>
                <Trash2 size={12} /> {en ? "Clear" : "清理"}
              </button>
            {/snippet}
          </DataGrid>
        </div>
      </section>
    {/if}
  </main>
</div>

<style>
  .settings-shell {
    display: grid;
    grid-template-columns: 204px minmax(0, 1fr);
    height: 100%;
    background: var(--canvas);
  }

  .st-nav {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 14px 10px;
    background: var(--surface-muted);
    border-right: 1px solid var(--border);
  }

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

  .st-main {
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
    gap: 12px;
    padding: 16px 18px;
    background: var(--surface);
    border: 1px solid var(--border);
    border-radius: 8px;
  }

  .card h2 { display: flex; align-items: center; gap: 7px; margin: 0; font-size: 15px; color: var(--text-strong); }
  .card-head { display: flex; align-items: flex-start; justify-content: space-between; gap: 10px; flex-wrap: wrap; }
  .desc { margin: 0; font-size: 12px; color: var(--text-muted); }

  .seg-row { display: flex; gap: 8px; flex-wrap: wrap; }
  .seg-btn {
    height: 34px;
    padding: 0 16px;
    border: 1px solid var(--border-strong);
    border-radius: 6px;
    background: var(--control);
    cursor: pointer;
  }
  .seg-btn.active { background: var(--accent-soft); border-color: var(--accent); color: var(--accent); font-weight: 600; }

  .accent-row { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .swatch-btn {
    display: grid;
    place-items: center;
    width: 34px;
    height: 34px;
    padding: 3px;
    border: 2px solid transparent;
    border-radius: 7px;
    background: transparent;
    cursor: pointer;
  }
  .swatch-btn.active { border-color: var(--text-strong); }
  .swatch-fill { width: 24px; height: 24px; border-radius: 5px; }
  .custom-picker { display: flex; align-items: center; gap: 8px; margin-left: 6px; font-size: 12px; }
  .custom-picker input[type="color"] { width: 38px; min-height: 30px; padding: 2px; }

  .wp-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(126px, 1fr)); gap: 10px; }
  .wp-card {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 5px;
    border: 2px solid var(--border);
    border-radius: 8px;
    background: var(--surface-elevated);
    font-size: 12px;
    cursor: pointer;
  }
  .wp-card.selected { border-color: var(--accent); box-shadow: 0 0 0 1px var(--accent); }
  .wp-thumb { height: 68px; border-radius: 5px; }

  .inline-field { display: flex; align-items: center; gap: 10px; font-size: 12px; }
  .inline-field input[type="color"] { width: 48px; min-height: 30px; padding: 2px; }

  .motion-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 10px; }
  .motion-opt {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 12px;
    border: 1px solid var(--border-strong);
    border-radius: 8px;
    background: var(--surface-muted);
    text-align: left;
    cursor: pointer;
  }
  .motion-opt.selected { border-color: var(--accent); background: var(--accent-soft); }
  .motion-opt strong { font-size: 13px; color: var(--text-strong); }
  .motion-opt span { font-size: 11px; color: var(--text-muted); line-height: 15px; }

  .split-row { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
  .grid-2 { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
  .field { display: grid; gap: 5px; font-size: 12px; color: var(--text-muted); }
  .card-foot { display: flex; justify-content: flex-end; }
  .btn-row { display: flex; gap: 8px; }

  .status-pills { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; }
  .pill-box {
    display: grid;
    gap: 3px;
    padding: 10px 12px;
    border-radius: 6px;
    background: var(--surface-muted);
    border: 1px solid var(--border);
  }
  .pill-box span { font-size: 11px; color: var(--text-subtle); }
  .pill-box strong { font-size: 13px; color: var(--text-strong); }
  .usage-grid { min-height: 220px; }
</style>
