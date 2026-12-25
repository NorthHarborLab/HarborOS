<script lang="ts">
  import { untrack } from "svelte";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { Info, RefreshCw, Server, ShieldCheck } from "@lucide/svelte";
  import {
    kernelApi,
    type AuthMeDto,
    type DesktopConfigDto,
    type SystemSettingsDto,
    type SystemStatusResponseDto,
  } from "../core/api";

  interface Props {
    config: DesktopConfigDto;
    me: AuthMeDto;
    onOpenSettings?: () => void;
  }

  let { config, me, onOpenSettings }: Props = $props();
  const en = $derived(harborEnv.locale === "en-US");
  let tab = $state<"status" | "security">("status");
  let status = $state.raw<SystemStatusResponseDto | null>(null);
  let settings = $state.raw<SystemSettingsDto | null>(null);
  let loading = $state(false);

  async function refresh() {
    loading = true;
    try {
      const [st, cfg] = await Promise.all([
        kernelApi.getSystemStatus(),
        kernelApi.getSystemSettings().catch(() => null),
      ]);
      status = st;
      settings = cfg;
    } finally {
      loading = false;
    }
  }

  $effect(() => {
    untrack(() => void refresh());
  });

  const modules = $derived(
    status
      ? [
          { id: "coreDb", label: en ? "Core Database (os_core.db)" : "核心数据库 (os_core.db)", ready: status.coreDb },
          { id: "secretsDb", label: en ? "Secrets Vault (os_secrets.db)" : "密钥数据库 (os_secrets.db)", ready: status.secretsDb },
          { id: "opsDb", label: en ? "Ops Database (os_ops.db)" : "运维数据库 (os_ops.db)", ready: status.opsDb },
          { id: "aiDb", label: en ? "AI Database (os_ai.db)" : "AI 数据库 (os_ai.db)", ready: status.aiDb },
          { id: "auditStore", label: en ? "Audit Partitions" : "滚动审计分区存储", ready: status.auditStore },
          { id: "hostAgent", label: en ? "HostAgent Privilege Daemon" : "HostAgent 特权守护进程", ready: status.hostAgent },
          { id: "packageSupervisor", label: en ? ".hpkg Process Supervisor" : ".hpkg 进程按需监管器", ready: status.packageSupervisor },
          { id: "cronScheduler", label: en ? "Cron Task Scheduler" : "定时任务调度器", ready: status.cronScheduler },
        ]
      : [],
  );

  const readyCount = $derived(modules.filter((m) => m.ready).length);
</script>

<div class="info-shell tabular-nums">
  <aside class="info-nav">
    <div class="brand">
      <img src="/login-assets/harbor-mark.png" alt="HarborOS" />
      <strong>{config.osName || "HarborOS"}</strong>
      <span>v{config.version}</span>
    </div>
    <button type="button" class={["nav-btn", { active: tab === "status" }]} onclick={() => (tab = "status")}>
      <Server size={15} /><span>{en ? "System Status" : "服务与状态"}</span>
    </button>
    <button type="button" class={["nav-btn", { active: tab === "security" }]} onclick={() => (tab = "security")}>
      <ShieldCheck size={15} /><span>{en ? "Security Baseline" : "安全基线"}</span>
    </button>
  </aside>

  <main class="info-main">
    <header class="toolbar">
      <span class="meta">
        {#if tab === "status"}
          {en ? "Native AOT Microkernel & Embedded Subsystem Readiness" : "Native AOT 微内核与 8 大核心子系统就绪状态"}
        {:else}
          {en ? "Global authentication, session & Sudo policies" : "全局登录、会话与 Sudo 提权安全策略基线"}
        {/if}
      </span>
      <button type="button" class="button" disabled={loading} onclick={() => void refresh()}>
        <RefreshCw size={14} />{en ? "Refresh" : "刷新"}
      </button>
      {#if tab === "security" && onOpenSettings}
        <button type="button" class="button primary" onclick={onOpenSettings}>
          {en ? "Edit in Settings" : "前往系统配置修改"}
        </button>
      {/if}
    </header>

    {#if tab === "status"}
      {#if status}
        <div class={["summary-bar", { healthy: readyCount === modules.length }]}>
          <span class="dot"></span>
          <div class="sum-copy">
            <strong>{readyCount === modules.length ? (en ? "All subsystems ready" : "全部子系统运行正常") : (en ? "Some subsystems degraded" : "部分子系统未就绪")}</strong>
            <small>{status.osDescription} · {status.architecture} · Kernel {status.kernelVersion}</small>
          </div>
          <span class="counter">{readyCount} / {modules.length}</span>
        </div>

        <div class="mod-grid">
          {#each modules as mod (mod.id)}
            <article class="mod-card">
              <Server size={16} class="mod-ico" />
              <div class="mod-info">
                <strong>{mod.label}</strong>
                <span class={["state", { ok: mod.ready }]}>{mod.ready ? (en ? "Ready" : "就绪") : (en ? "Offline" : "未连接")}</span>
              </div>
            </article>
          {/each}
        </div>
      {/if}

      <section class="facts-card">
        <h3><Info size={14} /> {en ? "Three-Origin & Runtime Facts" : "三源物理隔离与运行时信息"}</h3>
        <dl>
          <dt>{en ? "Account" : "当前账号"}</dt><dd>{me.displayName} (@{me.username})</dd>
          <dt>{en ? "Shell Origin (:81)" : "主管理源 (:81)"}</dt><dd class="mono">{config.shellOrigin}</dd>
          <dt>{en ? "Package Sandbox (:82)" : "软件包沙箱源 (:82)"}</dt><dd class="mono">{config.packageOrigin}</dd>
          <dt>{en ? "Dev Preview (:83)" : "本地预览代理 (:83)"}</dt><dd class="mono">{config.devPreviewOrigin}</dd>
          <dt>{en ? "Transport" : "传输安全模式"}</dt><dd>{config.isHttps ? "HTTPS Secure Context" : "HTTP LAN/IP Direct Mode"}</dd>
        </dl>
      </section>
    {:else if settings}
      <div class="sec-grid">
        <article class="sec-card"><span>{en ? "Session Duration" : "会话有效期"}</span><strong>{settings.sessionDurationHours} h</strong></article>
        <article class="sec-card"><span>{en ? "Sudo Elevation TTL" : "Sudo 提权时长"}</span><strong>{settings.sudoElevationTtlMinutes} min</strong></article>
        <article class="sec-card"><span>{en ? "Sudo Requires TOTP" : "Sudo 强制 TOTP"}</span><strong>{settings.requireMfaForSudo ? (en ? "Enabled" : "已启用") : (en ? "Disabled" : "未启用")}</strong></article>
        <article class="sec-card"><span>{en ? "Login Failure Limit" : "登录失败阈值"}</span><strong>{settings.loginFailureLimit}</strong></article>
        <article class="sec-card"><span>{en ? "Lockout Minutes" : "锁定分钟数"}</span><strong>{settings.loginLockMinutes} min</strong></article>
        <article class="sec-card"><span>{en ? "Min Password Length" : "密码最短长度"}</span><strong>{settings.passwordMinLength}</strong></article>
        <article class="sec-card"><span>{en ? "Audit Retention" : "审计保留天数"}</span><strong>{settings.auditRetentionDays} d</strong></article>
        <article class="sec-card"><span>{en ? "Package Idle Reaper" : "包进程空闲回收"}</span><strong>{settings.packageIdleTimeoutSeconds} s</strong></article>
      </div>
    {/if}
  </main>
</div>

<style>
  .info-shell { display: grid; grid-template-columns: 190px minmax(0, 1fr); height: 100%; background: var(--canvas); }
  .info-nav { display: flex; flex-direction: column; gap: 4px; padding: 16px 10px; background: var(--surface-muted); border-right: 1px solid var(--border); }
  .brand { display: flex; flex-direction: column; align-items: center; gap: 4px; padding-bottom: 14px; margin-bottom: 6px; border-bottom: 1px solid var(--border); }
  .brand img { width: 48px; height: 48px; border-radius: 10px; }
  .brand strong { font-size: 14px; color: var(--text-strong); }
  .brand span { font-size: 11px; color: var(--text-subtle); }
  .nav-btn { display: flex; align-items: center; gap: 9px; height: 34px; padding: 0 10px; border: none; border-radius: 6px; background: transparent; color: var(--text); font-size: 13px; text-align: left; cursor: pointer; }
  .nav-btn:hover { background: var(--control-hover); }
  .nav-btn.active { background: var(--accent-soft); color: var(--accent); font-weight: 500; }

  .info-main { display: flex; flex-direction: column; gap: 14px; padding: 14px 18px; overflow-y: auto; }
  .toolbar { display: flex; align-items: center; gap: 8px; }
  .meta { margin-right: auto; font-size: 12px; color: var(--text-muted); }

  .summary-bar { display: flex; align-items: center; gap: 12px; padding: 14px 16px; border-radius: 8px; background: var(--warning-soft); border: 1px solid var(--border); }
  .summary-bar.healthy { background: var(--success-soft); }
  .dot { width: 10px; height: 10px; border-radius: 50%; background: var(--warning); }
  .summary-bar.healthy .dot { background: var(--success); }
  .sum-copy { display: grid; gap: 2px; flex: 1; }
  .sum-copy strong { font-size: 14px; color: var(--text-strong); }
  .sum-copy small { font-size: 11px; color: var(--text-muted); }
  .counter { font-size: 18px; font-weight: 700; color: var(--text-strong); }

  .mod-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); gap: 10px; }
  .mod-card { display: flex; align-items: center; gap: 10px; padding: 12px; background: var(--surface); border: 1px solid var(--border); border-radius: 8px; }
  .mod-card :global(.mod-ico) { color: var(--accent); flex: none; }
  .mod-info { display: flex; flex-direction: column; gap: 3px; min-width: 0; }
  .mod-info strong { font-size: 12px; color: var(--text-strong); }
  .state { font-size: 11px; font-weight: 600; color: var(--warning); }
  .state.ok { color: var(--success); }

  .facts-card { padding: 14px 16px; background: var(--surface); border: 1px solid var(--border); border-radius: 8px; }
  .facts-card h3 { display: flex; align-items: center; gap: 6px; margin: 0 0 10px; font-size: 13px; color: var(--text-strong); }
  .facts-card dl { display: grid; grid-template-columns: 160px minmax(0, 1fr); gap: 7px 12px; margin: 0; font-size: 12px; }
  .facts-card dt { color: var(--text-muted); }
  .facts-card dd { margin: 0; overflow-wrap: anywhere; }
  .mono { font-family: var(--font-mono); }

  .sec-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(180px, 1fr)); gap: 10px; }
  .sec-card { display: flex; flex-direction: column; gap: 6px; padding: 14px; background: var(--surface); border: 1px solid var(--border); border-radius: 8px; }
  .sec-card span { font-size: 12px; color: var(--text-muted); }
  .sec-card strong { font-size: 18px; color: var(--text-strong); }
</style>
