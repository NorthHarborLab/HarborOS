<script lang="ts">
  import type { HarborLaunchIntent } from "@harbor/app-sdk";
  import { untrack, tick } from "svelte";
  import { harborEnv } from "@harbor/app-sdk/svelte";
  import { FormModal, type DataGridColumn, DataGrid } from "@harbor/ui";
  import {
    FolderOpen,
    Play,
    Plus,
    RefreshCw,
    Server,
    Square,
    Terminal,
    Trash2,
    Upload,
  } from "@lucide/svelte";
  import { hostApi, type FileEntryDto } from "../../core/hostApi";
  import {
    m2cApi,
    type SshProfileDto,
    type SshProfileInput,
    type TerminalWsFrame,
  } from "../../core/m2cApi";
  import { t } from "../../i18n/messages";

  let { initialIntent, intentSequence = 0 }: {
    initialIntent?: HarborLaunchIntent;
    intentSequence?: number;
  } = $props();

  const en = $derived(harborEnv.locale === "en-US");
  let profiles = $state.raw<SshProfileDto[]>([]);
  let nextId = 0;
  function makeSession(selectedProfileId: string | null = null) {
    return {
      id: ++nextId, selectedProfileId, connected: false, connecting: false,
      targetLabel: "", outputText: "", commandInput: "", socket: null as WebSocket | null,
      generation: 0, pendingInput: "", failure: "",
    };
  }
  type Session = ReturnType<typeof makeSession>;
  let sessions = $state([makeSession()]);
  let activeId = $state(1);
  const active = $derived(sessions.find(session => session.id === activeId) ?? sessions[0]);
  let error = $state("");
  let busy = $state(false);

  // Embedded quick SFTP/workspace transfer panel
  let showTransfer = $state(false);
  let transferFiles = $state.raw<FileEntryDto[]>([]);
  let uploadEl: HTMLInputElement | undefined = $state();

  // SSH Profile modal
  let profileModalOpen = $state(false);
  let editingId = $state<string | null>(null);
  let pName = $state("");
  let pHost = $state("");
  let pPort = $state(22);
  let pUser = $state("root");
  let pAuth = $state("key");
  let pSecret = $state("");
  let pDir = $state("~");

  let consoleEl: HTMLPreElement | undefined = $state();

  const transferCols = $derived<DataGridColumn<FileEntryDto>[]>([
    {
      key: "name",
      title: t("files.col.name"),
      render: (r) => (r.isDirectory ? `[${en ? "DIR" : "目录"}] ${r.name}` : r.name),
    },
    {
      key: "sizeBytes",
      title: t("files.col.size"),
      width: "90px",
      align: "right",
      render: (r) => (r.isDirectory ? "—" : `${Math.max(1, Math.round(r.sizeBytes / 1024))} KB`),
    },
  ]);

  function stripAnsi(raw: string): string {
    return raw.replace(/\u001b\[[0-9;?]*[A-Za-z]/g, "").replace(/\u001b\][^\u0007]*\u0007/g, "");
  }

  function appendOutput(chunk: string, session = active) {
    const cleaned = stripAnsi(chunk);
    const next = session.outputText + cleaned;
    session.outputText = next.length > 120_000 ? next.slice(next.length - 120_000) : next;
    queueMicrotask(() => {
      if (active === session && consoleEl) {
        consoleEl.scrollTop = consoleEl.scrollHeight;
      }
    });
  }

  $effect(() => {
    untrack(() => {
      void loadProfiles();
      void loadTransferFiles();
    });
    return () => {
      sessions.forEach(disconnectSocket);
    };
  });

  async function loadProfiles() {
    try {
      const res = await m2cApi.listSshProfiles();
      profiles = res.items;
    } catch (err) {
      error = err instanceof Error ? err.message : "";
    }
  }

  async function loadTransferFiles() {
    try {
      const res = await hostApi.listFiles("");
      transferFiles = res.items;
    } catch {
      // Optional drawer
    }
  }

  function disconnectSocket(session: Session) {
    session.generation++;
    session.pendingInput = "";
    if (session.socket) {
      try {
        session.socket.close();
      } catch {
        // Ignore close errors
      }
      session.socket = null;
    }
    session.connected = false;
    session.connecting = false;
  }

  async function connectSession(session: Session, input = "") {
    disconnectSocket(session);
    const generation = session.generation;
    session.pendingInput = input;
    session.failure = "";
    session.connecting = true;
    error = "";
    try {
      const ticketDto = await m2cApi.issueTerminalTicket(session.selectedProfileId);
      if (session.generation !== generation) return;
      session.targetLabel = ticketDto.targetLabel;
      const wsProto = window.location.protocol === "https:" ? "wss:" : "ws:";
      const wsUrl = `${wsProto}//${window.location.host}${ticketDto.wsPath}`;
      const ws = new WebSocket(wsUrl);
      session.socket = ws;

      ws.onopen = () => {
        if (session.generation !== generation) return;
        session.connecting = false;
        session.connected = true;
        if (session.pendingInput) {
          sendInput(session.pendingInput, session);
          session.pendingInput = "";
        }
      };

      ws.binaryType = "arraybuffer";
      const decoder = new TextDecoder();
      ws.onmessage = (ev) => {
        if (session.generation !== generation) return;
        if (ev.data instanceof ArrayBuffer) {
          appendOutput(decoder.decode(ev.data, { stream: true }), session);
          return;
        }
        try {
          const frame = JSON.parse(String(ev.data)) as TerminalWsFrame;
          if (frame.type === "ready" || frame.type === "output") {
            appendOutput(frame.data, session);
          } else if (frame.type === "error") {
            appendOutput(`\n[ERROR] ${frame.data}\n`, session);
          } else if (frame.type === "exit") {
            appendOutput(`\n[${en ? "Process exited with code" : "进程已退出，退出码"} ${frame.exitCode ?? 0}]\n`, session);
            session.connected = false;
          }
        } catch {
          appendOutput(String(ev.data), session);
        }
      };

      ws.onerror = () => {
        if (session.generation !== generation) return;
        session.failure = en ? "Terminal WebSocket error" : "终端 WebSocket 连接异常";
      };

      ws.onclose = () => {
        if (session.generation !== generation) return;
        session.connected = false;
        session.connecting = false;
      };
    } catch (err) {
      if (session.generation !== generation) return;
      session.connecting = false;
      session.failure = err instanceof Error ? err.message : en ? "Failed to open terminal" : "打开终端会话失败";
    }
  }

  function sendInput(raw: string, session = active) {
    if (!session.socket || session.socket.readyState !== WebSocket.OPEN) return;
    const frame: TerminalWsFrame = { type: "input", data: raw };
    session.socket.send(JSON.stringify(frame));
  }

  function activate(id: number) {
    activeId = id;
    void tick().then(() => {
      if (consoleEl) consoleEl.scrollTop = consoleEl.scrollHeight;
    });
  }

  function addSession(profileId: string | null = null) {
    sessions.push(makeSession(profileId));
    activate(nextId);
  }

  function chooseTarget(profileId: string | null) {
    if (active.connected || active.connecting || active.outputText) addSession(profileId);
    else active.selectedProfileId = profileId;
  }

  function closeSession(session: Session) {
    disconnectSocket(session);
    const index = sessions.indexOf(session);
    if (sessions.length === 1) addSession();
    sessions.splice(index, 1);
    if (activeId === session.id) activate(sessions[Math.max(0, index - 1)].id);
  }

  function openDirectory(path: string) {
    if (/[\x00-\x1f\x7f]/.test(path)) {
      error = en ? "Unsupported control character in path" : "路径包含不支持的控制字符";
      return;
    }
    // Workspace paths belong to the host, never to a remote SSH session.
    error = "";
    if (active.selectedProfileId) addSession();
    const safePath = path.startsWith("-") ? "./" + path : path || ".";
    const input = 'cd "' + safePath.replace(/["\\$`]/g, "\\$&").replace(/!/g, '"\'!\'"') + '"\n';
    if (active.connected) sendInput(input);
    else if (active.connecting) active.pendingInput = input;
    else void connectSession(active, input);
  }

  $effect(() => {
    void intentSequence;
    const path = initialIntent?.path;
    if (initialIntent?.kind === "open-directory" && path !== undefined) {
      untrack(() => openDirectory(path));
    }
  });

  function handleCommandSubmit(e: Event) {
    e.preventDefault();
    if (!active.connected) return;
    const line = active.commandInput;
    active.commandInput = "";
    appendOutput(`$ ${line}\n`);
    sendInput(`${line}\n`);
  }

  function openProfileModal(item?: SshProfileDto) {
    error = "";
    editingId = item?.id ?? null;
    pName = item?.name ?? "";
    pHost = item?.host ?? "";
    pPort = item?.port ?? 22;
    pUser = item?.username ?? "root";
    pAuth = item?.authKind ?? "key";
    pSecret = item?.secretKeyRef ?? "";
    pDir = item?.defaultDirectory ?? "~";
    profileModalOpen = true;
  }

  async function saveProfile() {
    if (busy) return;
    busy = true;
    error = "";
    const payload: SshProfileInput = {
      name: pName.trim(),
      host: pHost.trim(),
      port: Number(pPort) || 22,
      username: pUser.trim(),
      authKind: pAuth,
      secretKeyRef: pSecret.trim() || null,
      defaultDirectory: pDir.trim() || "~",
    };
    try {
      if (editingId) {
        await m2cApi.updateSshProfile(editingId, payload);
      } else {
        await m2cApi.createSshProfile(payload);
      }
      profileModalOpen = false;
      await loadProfiles();
    } catch (err) {
      error = err instanceof Error ? err.message : en ? "Save failed" : "保存失败";
    } finally {
      busy = false;
    }
  }

  async function removeProfile(id: string) {
    try {
      await m2cApi.deleteSshProfile(id);
      if (!active.connected && !active.connecting && active.selectedProfileId === id) {
        active.selectedProfileId = null;
      }
      await loadProfiles();
    } catch (err) {
      error = err instanceof Error ? err.message : "";
    }
  }

  async function handleQuickUpload(ev: Event) {
    const input = ev.currentTarget as HTMLInputElement;
    const file = input.files?.[0];
    input.value = "";
    if (!file) return;
    const bytes = new Uint8Array(await file.arrayBuffer());
    let bin = "";
    for (let i = 0; i < bytes.length; i += 1) {
      bin += String.fromCharCode(bytes[i]!);
    }
    try {
      await hostApi.uploadFileBase64("", file.name, btoa(bin));
      await loadTransferFiles();
    } catch (err) {
      error = err instanceof Error ? err.message : "";
    }
  }
</script>

<div class="term-shell">
  <aside class="term-sidebar">
    <div class="side-section">
      <div class="side-heading">{t("term.localShell")}</div>
      <button
        type="button"
        class={["host-item", { active: active.selectedProfileId === null }]}
        onclick={() => chooseTarget(null)}
      >
        <Terminal size={14} />
        <span>{en ? "HarborOS host Bash" : "HarborOS 主机 Bash"}</span>
      </button>
    </div>

    <div class="side-section grow">
      <div class="side-heading-row">
        <span>{t("term.sshProfiles")}</span>
        <button type="button" class="icon-btn" onclick={() => openProfileModal()} title={t("term.newProfile")}>
          <Plus size={14} />
        </button>
      </div>

      <div class="profile-list">
        {#each profiles as prof (prof.id)}
          <div class={["profile-card", { active: active.selectedProfileId === prof.id }]}>
            <button
              type="button"
              class="profile-select"
              onclick={() => chooseTarget(prof.id)}
            >
              <Server size={14} />
              <div class="profile-meta">
                <strong>{prof.name}</strong>
                <span>{prof.username}@{prof.host}:{prof.port}</span>
              </div>
            </button>
            <div class="profile-mini-actions">
              <button type="button" class="mini-link" onclick={() => openProfileModal(prof)}>
                {t("common.edit")}
              </button>
              <button type="button" class="mini-link danger" aria-label={t("common.delete")} onclick={() => void removeProfile(prof.id)}>
                <Trash2 size={12} />
              </button>
            </div>
          </div>
        {/each}
      </div>
    </div>
  </aside>

  <section class="term-main">
    <div class="session-tabs">
      {#each sessions as session (session.id)}
        <div class={["session", { current: session === active }]}>
          <button aria-pressed={session === active} onclick={() => activate(session.id)}>
            <span class={["status-dot", { online: session.connected }]}></span>
            {session.targetLabel || profiles.find(p => p.id === session.selectedProfileId)?.name || t("term.localShell")} · {session.id}
          </button>
          <button aria-label={en ? "Close session" : "关闭会话"} onclick={() => closeSession(session)}>×</button>
        </div>
      {/each}
      <button title={en ? "New session" : "新建会话"} onclick={() => addSession()}><Plus size={15}/></button>
    </div>
    <div class="term-toolbar">
      <div class="status-group">
        <span class={["status-dot", { online: active.connected }]}></span>
        {active.connected ? (en ? "Connected" : "已连接") : active.connecting ? (en ? "Connecting…" : "连接中…") : (en ? "Offline" : "未连接")}
        <span class="target-text">
          {active.connected
            ? active.targetLabel
            : active.selectedProfileId
              ? (profiles.find((p) => p.id === active.selectedProfileId)?.name ?? "SSH")
              : t("term.localShell")}
        </span>
      </div>

      <div class="toolbar-btns">
        {#if !active.connected}
          <button
            type="button"
            class="btn primary"
            disabled={active.connecting}
            onclick={() => void connectSession(active)}
          >
            <Play size={14} />
            <span>{t("term.connect")}</span>
          </button>
        {:else}
          <button type="button" class="btn" onclick={() => sendInput("\u0003")}>
            <span>Ctrl+C</span>
          </button>
          <button type="button" class="btn" onclick={() => disconnectSocket(active)}>
            <Square size={13} />
            <span>{t("term.disconnect")}</span>
          </button>
        {/if}
        <button type="button" class="btn" onclick={() => (active.outputText = "")}>
          <span>{t("term.clear")}</span>
        </button>
        <button
          type="button"
          class={["btn", { active: showTransfer }]}
          onclick={() => {
            showTransfer = !showTransfer;
            if (showTransfer) void loadTransferFiles();
          }}
        >
          <FolderOpen size={14} />
          <span>{en ? "Workspace SFTP" : "工作区快传"}</span>
        </button>
      </div>
    </div>

    {#if error || active.failure}
      <div class="error-banner" role="alert">{error || active.failure}</div>
    {/if}

    <div class="quick-Macro-bar">
      {#each ["pwd && ls -la", "uname -a", "df -h", "free -h", "ip -br addr"] as cmd (cmd)}
        <button
          type="button"
          class="macro-chip"
          disabled={!active.connected}
          onclick={() => {
            appendOutput(`$ ${cmd}\n`);
            sendInput(`${cmd}\n`);
          }}
        >
          {cmd}
        </button>
      {/each}
    </div>

    <div class="console-split">
      <div class="console-pane">
        <pre bind:this={consoleEl} class="terminal-screen">{active.outputText || (en ? "Click 'Connect Session' (requires active Sudo elevation) to open an isolated shell stream." : "点击上方「新建会话」（需已激活 Sudo 提权）连接受控交互式 Shell 终端。")}</pre>
        <form class="cmd-bar" onsubmit={handleCommandSubmit}>
          <span class="prompt-glyph">$</span>
          <input
            class="cmd-input"
            bind:value={active.commandInput}
            disabled={!active.connected}
            placeholder={t("term.cmdPlaceholder")}
          />
          <button type="submit" class="btn primary" disabled={!active.connected || !active.commandInput.trim()}>
            <span>{t("term.send")}</span>
          </button>
        </form>
      </div>

      {#if showTransfer}
        <div class="transfer-pane">
          <div class="transfer-head">
            <span>{en ? "Workspace Files" : "受控工作区文件"}</span>
            <div class="transfer-btns">
              <button type="button" class="btn" onclick={() => uploadEl?.click()}>
                <Upload size={13} />
                <span>{t("files.upload")}</span>
              </button>
              <input bind:this={uploadEl} type="file" class="hidden-file" onchange={handleQuickUpload} />
              <button type="button" class="btn" aria-label={t("common.refresh")} onclick={() => void loadTransferFiles()}>
                <RefreshCw size={13} />
              </button>
            </div>
          </div>
          <div class="transfer-grid">
            <DataGrid
              columns={transferCols}
              rows={transferFiles}
              rowKey={(r) => r.relativePath}
              actionsTitle={t("common.actions")}
              actionsWidth="80px"
              emptyText={en ? "Empty" : "空目录"}
            >
              {#snippet actions(row)}
                {#if !row.isDirectory}
                  <a class="mini-link" href={hostApi.downloadUrl(row.relativePath)} download={row.name}>
                    {t("files.download")}
                  </a>
                {:else}
                  <span>—</span>
                {/if}
              {/snippet}
            </DataGrid>
          </div>
        </div>
      {/if}
    </div>
  </section>
</div>

<FormModal
  open={profileModalOpen}
  title={editingId ? t("term.editProfile") : t("term.newProfile")}
  saving={busy}
  confirmLabel={t("common.save")}
  cancelLabel={t("common.cancel")}
  resetLabel={t("common.reset")}
  onclose={() => (profileModalOpen = false)}
  onreset={() => openProfileModal(profiles.find(p => p.id === editingId))}
  onconfirm={() => void saveProfile()}
>
  {#if error}<div class="error-banner" role="alert">{error}</div>{/if}
  <div class="two-col">
    <label class="field">
      <span>{t("secrets.name")}</span>
      <input class="input" bind:value={pName} required placeholder="prod-db-01" />
    </label>
    <label class="field">
      <span>{t("term.host")}</span>
      <input class="input" bind:value={pHost} required placeholder="10.0.1.25" />
    </label>
    <label class="field">
      <span>{t("term.port")}</span>
      <input type="number" min={1} max={65535} class="input" bind:value={pPort} required />
    </label>
    <label class="field">
      <span>{t("term.user")}</span>
      <input class="input" bind:value={pUser} required placeholder="root" />
    </label>
    <label class="field">
      <span>{t("term.authKind")}</span>
      <select class="input" bind:value={pAuth}>
        <option value="key">{en ? "SSH private key" : "SSH 私钥"}</option>
        <option value="password">{en ? "Password" : "密码"}</option>
      </select>
    </label>
    <label class="field">
      <span>{t("term.secretRef")}</span>
      <input class="input" bind:value={pSecret} placeholder="ssh_prod_key" />
    </label>
    <label class="field full">
      <span>{t("term.defaultDir")}</span>
      <input class="input" bind:value={pDir} placeholder="~" />
    </label>
  </div>
</FormModal>

<style>
  .session-tabs, .session, .session-tabs button { display: flex; align-items: center; gap: 5px; }
  .session-tabs { overflow-x: auto; flex: none; font-variant-numeric: tabular-nums; }
  .session { border-radius: 6px; background: var(--surface-muted); }
  .session.current { background: var(--accent-soft); box-shadow: inset 0 -2px var(--accent); }
  .session-tabs button { background: transparent; border: none; border-radius: 6px; color: var(--text); cursor: pointer; padding: 7px; white-space: nowrap; }
  .session-tabs button:hover { background: var(--control-hover); }
  .status-group { background: var(--surface-subtle); border-radius: 16px; padding: 5px 10px; font-size: 12px; }
  .term-shell {
    display: grid;
    grid-template-columns: 225px minmax(0, 1fr);
    font-variant-numeric: tabular-nums;
    overflow: auto;
    height: 100%;
    min-height: 0;
  }

  .term-sidebar {
    display: flex;
    flex-direction: column;
    gap: 12px;
    padding: 10px;
    border-right: 1px solid var(--border);
    background: var(--surface);
    min-height: 0;
  }

  .side-section {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .side-section.grow {
    flex: 1;
    min-height: 0;
  }

  .side-heading,
  .side-heading-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: 11.5px;
    font-weight: 600;
    color: var(--text-muted);
    text-transform: uppercase;
  }

  .icon-btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 24px;
    height: 24px;
    border-radius: 5px;
    border: 1px solid var(--border);
    background: transparent;
    color: var(--text);
    cursor: pointer;
  }

  .host-item {
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 7px 9px;
    border-radius: 6px;
    border: 1px solid var(--border);
    background: transparent;
    color: var(--text);
    font-size: 12.5px;
    cursor: pointer;
    text-align: left;
  }

  .host-item.active,
  .profile-card.active {
    border-color: var(--accent);
    background: color-mix(in srgb, var(--accent) 12%, transparent);
  }

  .profile-list {
    display: flex;
    flex-direction: column;
    gap: 6px;
    overflow-y: auto;
    min-height: 0;
  }

  .profile-card {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 6px 8px;
    border-radius: 6px;
    border: 1px solid var(--border);
  }

  .profile-select {
    display: flex;
    align-items: center;
    gap: 8px;
    border: none;
    background: transparent;
    color: var(--text);
    padding: 0;
    text-align: left;
    cursor: pointer;
  }

  .profile-meta {
    display: flex;
    flex-direction: column;
    font-size: 12px;
    overflow: hidden;
  }

  .profile-meta span {
    font-size: 11px;
    color: var(--text-muted);
    font-family: var(--font-mono);
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .profile-mini-actions {
    display: flex;
    justify-content: flex-end;
    gap: 8px;
  }

  .mini-link {
    border: none;
    background: transparent;
    color: var(--accent);
    font-size: 11.5px;
    text-decoration: none;
    cursor: pointer;
    padding: 0;
  }

  .mini-link.danger {
    color: var(--danger);
  }

  .term-main {
    overflow: auto;
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 10px 12px;
    min-width: 0;
    min-height: 0;
  }

  .term-toolbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    flex-wrap: wrap;
  }

  .status-group,
  .toolbar-btns {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
  }

  .status-dot {
    width: 8px;
    height: 8px;
    border-radius: 999px;
    background: var(--text-muted);
  }

  .status-dot.online {
    background: var(--success, #16a34a);
  }

  .target-text {
    font-size: 12.5px;
    font-family: var(--font-mono);
    color: var(--text-muted);
  }

  .btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 6px;
    height: 30px;
    padding: 0 12px;
    line-height: 1;
    border-radius: 6px;
    border: 1px solid var(--border);
    background: var(--surface);
    color: var(--text);
    font-size: 12.5px;
    cursor: pointer;
  }

  .btn.primary,
  .btn.active {
    background: var(--accent);
    color: var(--on-accent);
    border-color: var(--accent);
  }

  .btn:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }

  .error-banner {
    padding: 7px 10px;
    border-radius: 6px;
    background: color-mix(in srgb, var(--danger) 14%, transparent);
    border: 1px solid color-mix(in srgb, var(--danger) 40%, transparent);
    color: var(--danger);
    font-size: 12.5px;
  }

  .quick-Macro-bar {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
  }

  .macro-chip {
    padding: 3px 8px;
    border-radius: 5px;
    border: 1px solid var(--border);
    background: var(--surface);
    color: var(--text-muted);
    font-family: var(--font-mono);
    font-size: 11.5px;
    cursor: pointer;
  }

  .macro-chip:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }

  .console-split {
    display: flex;
    flex: 1;
    gap: 10px;
    min-height: 165px;
  }

  .console-pane {
    display: flex;
    flex-direction: column;
    flex: 1;
    gap: 8px;
    min-width: 0;
    min-height: 0;
  }

  .terminal-screen {
    flex: 1;
    margin: 0;
    padding: 12px;
    border-radius: 8px;
    border: 1px solid var(--border);
    user-select: text;
    background: #141414;
    color: #e5e7eb;
    font-family: var(--font-mono);
    font-size: 12.5px;
    line-height: 1.5;
    overflow: auto;
    white-space: pre-wrap;
    word-break: break-word;
  }

  .cmd-bar {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .prompt-glyph {
    font-family: var(--font-mono);
    font-weight: 700;
    color: var(--accent);
  }

  .cmd-input {
    flex: 1;
    height: 32px;
    padding: 0 10px;
    border-radius: 6px;
    border: 1px solid var(--border);
    background: var(--surface-input, var(--surface));
    color: var(--text);
    font-family: var(--font-mono);
    font-size: 12.5px;
  }

  .transfer-pane {
    width: 300px;
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 8px;
    border-radius: 8px;
    border: 1px solid var(--border);
    background: var(--surface);
    min-height: 0;
  }

  .transfer-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: 12px;
    font-weight: 600;
  }

  .transfer-btns {
    display: flex;
    gap: 4px;
  }

  .transfer-grid {
    flex: 1;
    min-height: 0;
  }

  .hidden-file {
    display: none;
  }

  .two-col {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 12px;
  }

  .full {
    grid-column: 1 / -1;
  }

  .field {
    display: flex;
    flex-direction: column;
    gap: 5px;
    font-size: 12.5px;
    color: var(--text-muted);
  }

  .input {
    height: 32px;
    padding: 0 10px;
    border-radius: 6px;
    border: 1px solid var(--border);
    background: var(--surface-input, var(--surface));
    color: var(--text);
    font-size: 13px;
  }

  @media (max-width: 760px) {
    .term-shell {
      grid-template-columns: 1fr;
    }

    .two-col {
      grid-template-columns: 1fr;
    }
  }
</style>
