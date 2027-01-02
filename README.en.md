<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="web/apps/shell/public/login-assets/mistyberry-logo-dark.png" />
  <img src="web/apps/shell/public/login-assets/mistyberry-logo.png" alt="MistyBerry Logo" width="360" />
</picture>

# MistyBerry

**One always-on Linux machine, your personal workspace and data platform**

[简体中文](README.md) · **English**

[![.NET 11 Native AOT](https://img.shields.io/badge/.NET%2011-Native%20AOT-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![Vue 3](https://img.shields.io/badge/Vue%203-Pinia%20%2B%20Fluent%20UI-42B883?style=flat-square&logo=vuedotjs)](https://vuejs.org/)
[![SQLite WAL](https://img.shields.io/badge/Storage-Embedded%20SQLite%20WAL-003B57?style=flat-square&logo=sqlite)](https://www.sqlite.org/)
[![Linux](https://img.shields.io/badge/OS-Debian%20%2F%20Ubuntu%20x64-E95420?style=flat-square&logo=linux)](#quick-start)
[![License](https://img.shields.io/badge/License-MITNC--1.0%20%2B%20Commercial%20Notice-0067C0?style=flat-square)](LICENSE)

<br />

<img src="docs/screenshots/desktop-hero.png" alt="MistyBerry Dark Desktop and Start Menu" width="100%" />

</div>

---

## What is MistyBerry?

**MistyBerry** is a self-hosted personal workspace and data platform running on an existing Linux host, combining host administration, personal NAS, AI agents and lightweight coding. It is not an operating system and does not replace Linux.

MistyBerry pairs a **`.NET 11` Native AOT** microkernel and privileged host daemon with a **Windows 11 Fluent multi-window desktop**, a **signed `.mbpkg` full-stack package ecosystem**, and built-in suites covering **Linux ops, file & object storage, Docker, databases, API debugging, a Monaco IDE, and AI coding**.

Use `http://<server-ip>:81` for local development or controlled test networks. Production and public access require HTTPS/WSS. A Debian host can also boot directly into a **Chromium Kiosk desktop**.

---

## Key Highlights

| Area | Capabilities |
| --- | --- |
| **Zero-Reflection Native AOT Microkernel** | Both `mistyberry-kernel` and `mistyberry-host-agent` compile to native Linux binaries with `.NET 11` Native AOT. The kernel uses five SQLite WAL database families and ships with `libe_sqlite3.so`. |
| **Multi-window Web Desktop Shell** | Vue 3 + Pinia + built-in zero-dependency compositor motion engine; light/dark themes, custom accent colors & wallpapers, window snapping/pinning/minimizing, `Ctrl+K` command palette, desktop widgets, mouse Back/Forward navigation guard, and live `zh-CN` / `en-US` switching without reload. |
| **`.mbpkg` Full-Stack Package Ecosystem** | System and third-party apps ship as `.mbpkg` bundles signed with ECDSA P-256 / SHA-256. The kernel manages APT checks and installation, capability grants, widgets and file handlers. App backends use Unix domain sockets and run on demand or as daemons according to their manifests. |
| **3-Origin Physical Isolation & Raw-IP Friendly** | `:81` (Shell & controlled gateway), `:82` (cross-origin read-only package sandbox stripping cookies/auth headers), and `:83` (60-second single-use encrypted ticket dev preview proxy). Origins derive dynamically from request `Host` with feature fallbacks required on plain HTTP. |
| **Native Linux Identity & Hardware Security** | Authenticates directly against Linux PAM accounts with TOTP MFA, optional hardware **TPM 2.0** key protection, short-lived Sudo elevation, 30-second anti-lockout firewall rollback, monthly rolling audit databases, and tiered notifications (Webhook / SMTP / Telegram). |
| **Headless Service + Optional Boot-to-Desktop** | Runs headless via `systemd` by default with zero X11/Wayland requirements. Optionally install a minimal `Debian + Xorg/Wayland + Chromium` kiosk session on the same machine. |

---

## Screenshots

<table>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/software-center.png" alt="Software Center and .mbpkg Ecosystem" />
      <p align="center"><b>Software Center (.mbpkg Ecosystem)</b><br />Signature verification, capability grants & live wake/sleep lifecycle</p>
    </td>
    <td width="50%">
      <img src="docs/screenshots/resource-monitor.png" alt="MistyBerry Resources Monitor" />
      <p align="center"><b>MistyBerry Resources</b><br />Live CPU, memory, disk, network & process telemetry via HostAgent</p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/system-settings.png" alt="Microkernel Subsystem Health" />
      <p align="center"><b>Microkernel Health Panel</b><br />Light Fluent theme · Live status of all 8 core kernel subsystems</p>
    </td>
    <td width="50%">
      <img src="docs/screenshots/command-palette.png" alt="Ctrl+K Command Palette" />
      <p align="center"><b>Ctrl+K Command Palette</b><br />Instant launcher for apps, windows, snap layouts & developer commands</p>
    </td>
  </tr>
  <tr>
    <td colspan="2" align="center">
      <img src="docs/screenshots/login-screen.png" alt="MistyBerry Login Screen" width="76%" />
      <p align="center"><b>Login Screen</b> · Native Linux PAM authentication with TOTP MFA and one-click theme toggle</p>
    </td>
  </tr>
</table>

---

## Built-In Suites & Official `.mbpkg` Ecosystem

### 1. Eleven Official Standalone Apps (`.mbpkg`)

Install individual apps from Software Center. Each manifest lists the required permissions, system dependencies, and backend lifecycle.

| App | Highlights |
| --- | --- |
| **[MistyBerry Mind](apps/mistyberry-mind/README.md)** | [Version 0.1.17](apps/mistyberry-mind/README.md#0117-只读派工与验收) supports manual resumption, step-by-step read-only dispatch and review across apps. Use past results to choose an engine, check per-turn costs and record reasons for rework. Choose a browser with the [browser picker](apps/mistyberry-mind/README.md#0113-选择浏览器). [Version 0.1.12](apps/mistyberry-mind/README.md#0112-浏览器指令) adds chat commands for opening, scrolling and taking over browser sessions. Includes a personal library, seven-day trends, feedback and reversible reminder pauses. It supports independent model reviews, template apps, decision history, restore drills and [offline handoff](sdk/MistyBerry.Ark/README.md). It supports per-project memory review, corrections and deletion. Users can enable validated read-only workflows. Every use requires fresh authorization. It supports text and voice chat in light and dark themes. An optional [local routing policy](docs/sdk.md#候选路由) can reorder existing read-only cards. The sidebar shows MCP activity for Photos and Board. The conversation follows streamed replies over a fixed waveform background. Supports API, isolated CLI and offline modes. |
| **MistyBerry Code** | Full-stack code studio: Monaco multi-tab editor, shared workspace write locks, full-text search & Git |
| **MistyBerry Agent** | AI coding workbench with system AI routing, CLI agents, diff review, Git, terminals, and [development page checks](apps/mistyberry-agent/README.md#验证开发页面) in MistyBerry Browser. See [upgrade order and permissions](docs/deployment.md#agent-开发页面验证升级) |
| **MistyBerry Board** | Personal whiteboard & task canvas: multi-workspace infinite board, status-bound swimlanes with drag-to-status sync, image attachments, start/due/reminder scheduling, dependency edges, desktop widget & controlled MCP service |
| **MistyBerry Docker** | Container & Compose manager: containers, images, networks, volumes, live log streaming & interactive exec |
| **[MistyBerry DB](apps/mistyberry-db/README.md)** | Multi-engine database studio (2.1.0): SQLite, PostgreSQL, MySQL & Redis with activity-rail workspace & folder explorer tree, pooled relational connections & instant table open, visual designers, inline cell-to-SQL editing, token-pill 22-operator filter bar & header sorting, PG case-sensitive IntelliSense & EXPLAIN, structure/data sync, 7-format streaming import/export, personal secret support & key-value editor |
| **MistyBerry ApiMan** | API workbench: collections, environments, HTTP / SSE / WebSocket debugging & `.http` import/export |
| **[MistyBerry Browser](apps/mistyberry-browser/README.md)** | Version 0.2.14 supports [Chrome and Docker extensions](apps/mistyberry-browser/README.md#连接扩展) and defaults to persistent [personal browsing](apps/mistyberry-browser/README.md#浏览模式) for manual launches. Mind only opens and controls collaboration sessions. Each mode keeps separate sign-ins. Users can grant intranet access per session, select uploads from MistyBerry or the current device, sync Chrome bookmarks and use mouse navigation buttons. The app provides its own window controls and an auto-hiding toolbar, and can build a missing image, [test the desktop and adjust container limits](apps/mistyberry-browser/README.md#桌面环境与自检). It supports optional container audio, H.264 streaming over WebRTC for controlled HTTP deployments and [live performance metrics](apps/mistyberry-browser/README.md#实时性能). Each account can choose the default system sandbox or [Docker + Selkies](apps/mistyberry-browser/README.md#selkies) for new desktop and Mind sessions. Authorize the container configuration once. Control remote Chrome directly. Manual takeover blocks automated observation and interaction. Scout and [Agent page checks](apps/mistyberry-browser/README.md#开发页面验证) always use the system sandbox. |
| **MistyBerry Ladder** | Host traffic routing: rule sets, node subscriptions, DNS probing & controlled TUN proxy orchestration |
| **[MistyBerry Photos](docs/mistyberry-photos.md)** | Browse multiple folders by day, month or year. Set separate concurrency limits for media analysis and folder scans. Generate thumbnails and group people, scenes and places locally in the background. Create manual or rule-based albums and share live updates to manual albums with selected accounts. Files combines sources in the Photos library. Photos supports local privacy checks, a separate password for private albums, optional Chinese image search, JPEG metadata updates and scheduled uploads from Android. Download the search model on demand or import it offline. |
| **MistyBerry DevKit** | Official full-stack SDK reference package demonstrating private storage, widgets, file handlers & OS bridges |

### 2. Twenty-Four Built-In System Packages (Protected System `.mbpkg` with Upgrade & Factory Rollback)

- **Files & Storage**: `MistyBerry File` (app-registered libraries, local directories, archives and mounted cloud buckets), `Object Storage` (S3 / R2 / MinIO / OSS providers & buckets), `MistyBerry Disks` (partitions, mounts, SMART, LUKS2 & RAID), `MistyBerry Backup` (encrypted online 5-DB archives & verification)
- **Host Ops & Networking**: `MistyBerry Terminal` (local & SSH PTY + SFTP), `MistyBerry Resources`, `MistyBerry Services` (systemd units & journald), `MistyBerry Apt` (APT package manager), `MistyBerry FW` (iptables with 30s auto-rollback), `MistyBerry Gateway` (reverse proxy), `MistyBerry Net` (listening ports & `:83` dev preview), `System Logs`
- [MistyBerry AI Runtime](apps/system/ai-runtime/README.md) handles Codex, agy, OpenCode, DeepSeek Harness, Cursor and model protocols in a background process. After the initial paired installation, compatible package upgrades keep the desktop kernel running.
- [MistyBerry Agent 1.13.0](apps/mistyberry-agent/README.md#编程助手的补丁与测试) adds per-turn history controls, usage limits, patch review, offline tests and coordinated Git worktrees. After phase six, [upgrade Agent independently](docs/deployment.md#第七阶段-agent-升级).
- [AI Settings](apps/system/ai-settings/web/README.md) shows engine and sign-in status, manages skills and MCP servers, and previews changes for five CLI targets. Review the [upgrade sequence](docs/deployment.md#第六阶段引擎升级) and [verification results](docs/ai-roadmap.md#第六阶段的引擎接入).
- **AI & Automation**: `AI Settings` (capability routing, pricing, [optional offline Chinese classification](docs/offline-decision.md), [opt-in online decisions](docs/online-decision.md), and [local reranking](docs/adr/0049-local-rerank.md)), `AI Playground` (route previews and sample calls), `AI Usage` (routing records and usage limits), `Task Scheduler` (Cron jobs)
- **Governance & Security**: `Software Center`, `User Management` (accounts, Sudo & per-app grants), `Secret Vault` (encrypted secrets & app allowlists), `System Audit` (monthly rolling audit store), `Notifications`, `Notification Channels` (Webhook / SMTP / Telegram)
- **Desktop Built-Ins**: `Calculator`, `Calendar`, `Memos (with scheduled reminders)`

---

## Architecture

```mermaid
flowchart TB
    Browser["Browser / Kiosk Chromium"]
    Kernel["mistyberry-kernel (.NET 11 Native AOT)"]
    DBs["5 Embedded SQLite WAL DBs (core / secrets / ops / ai / audit)"]
    Agent["mistyberry-host-agent (PTY / Disks / iptables / systemd / APT)"]
    Apps["Full-Stack .mbpkg Apps (MistyBerry Code / Agent / Docker / DB / ApiMan)"]

    Browser -->|Port 81 Shell & Controlled Gateway| Kernel
    Browser -->|Port 82 Cross-Origin Read-Only Sandbox| Kernel
    Browser -->|Port 83 Encrypted Ticket Dev Preview| Kernel

    Kernel -->|SQLite WAL| DBs
    Kernel -->|Unix Socket| Agent
    Kernel <-->|Dual UDS and app lifecycle| Apps
```

### Three-Origin Ports

| Port | Origin Role | Purpose |
| --- | --- | --- |
| `:81` | **Shell & API** | Vue 3 desktop shell, authentication, system APIs & controlled `.mbpkg` gateway |
| `:82` | **Package Sandbox** | Cross-origin read-only static host for all system and third-party `.mbpkg` frontends (strips cookies/auth) |
| `:83` | **Dev Preview** | Local dev server HTTP / WebSocket HMR preview proxy via 60s single-use encrypted tickets |

---

## Quick Start

**Moving data from a previous installation?** Verify that you can restore your backup before installing MistyBerry from scratch. Use the [migration checklist](docs/deployment.md#旧实例数据迁移与验收) to check accounts, app data, folder permissions and scheduled tasks. The development startup script below replaces the local instance.

### Prerequisites

- **OS**: Debian 12 / 13 or Ubuntu 22.04 / 24.04 (`linux-x64`)
- **Build Toolchain**: `.NET 11 SDK`, `Node.js 24 LTS`, [the workspace pnpm version](web/package.json), `clang` & `zlib1g-dev` (for Native AOT linking)

### 1. Build and verify

Use a dedicated development environment. The script replaces build outputs, clears local MistyBerry.AppSdk caches and runs application builds. Follow the [verification matrix](docs/testing.md) for the actual system packages, independent application tests and offline verification.

```bash
git clone https://github.com/NorthHarborLab/MistyBerry.git
cd MistyBerry

# Run the milestone script. See docs/testing.md for its scope.
bash scripts/verify/verify-mistyberry.sh
```

### 2. Start an isolated development instance

The script uses `sudo -n`, replaces local instances and listens on all interfaces. Run it on an isolated test host only. Keep it off public networks and production hosts.

```bash
bash scripts/dev/start-mistyberry.sh
```

Open `http://127.0.0.1:81` and sign in with a test account. Follow the [deployment guide](docs/deployment.md) for production service identities, credentials and TLS.

### 3. Optional: Boot-to-Desktop Kiosk Mode

To turn a minimal Debian machine into a dedicated boot-to-desktop MistyBerry workstation:

```bash
# Supports xorg (Xorg + Openbox + Chromium) or wayland (Cage + Chromium)
sudo bash deploy/kiosk-optional/install-debian-kiosk.sh wayland
```

---

## Repository Layout

| Directory | Description |
| --- | --- |
| `kernel/` | T0 Native AOT core (`MistyBerry.Kernel`, `MistyBerry.HostAgent`, `MistyBerry.HostBridge`, `MistyBerry.Sqlite`, `MistyBerry.Crypto`) |
| `sdk/` | `MistyBerry.AppSdk` for full-stack `.mbpkg` apps and `MistyBerry.Packager` (ECDSA P-256 / SHA-256 signing CLI) |
| `web/` | Vue 3 Desktop Shell (`apps/shell`), shared UI/contracts/SDK/storage packages (`packages/*`) & Playwright tests |
| `apps/system/` | 24 built-in system `.mbpkg` packages and build scripts |
| `apps/mistyberry-*/` | Source, manifests, dependency lockfiles, and build scripts for ten standalone apps |
| `deploy/` | `systemd` service units and optional `kiosk-optional/` Debian desktop installer |
| `tests/` | Kernel, SQLite migration, cryptography, 3-origin gateway & `.mbpkg` runtime tests |
| `docs/` | [Documentation Index](docs/README.md), [Engineering Handbook](docs/engineering.md) & [UI Design System](docs/ui-design-system.md) |
| `AGENT.md` | Engineering standards, Native AOT rules & verification gates |
| `AGENTS.md` | AI agent entry point and collaboration rules |

---

## Documentation Index

See the [engineering index](docs/README.md), [contributing guide](CONTRIBUTING.md), [security policy](SECURITY.md) and [changelog](CHANGELOG.md).

- **[AGENT.md](AGENT.md)** — Authoritative engineering standards and architectural rules
- **[AGENTS.md](AGENTS.md)** — AI agent reading order and workflow guidelines
- **[docs/engineering.md](docs/engineering.md)** — Engineering, `.mbpkg`/SDK lockfile, security & deployment handbook
- **[Software Center JSON repositories](docs/software-repositories.md)** — Publish signed indexes with icon and download URLs, resume transfers, review updates and build offline mirrors.
- **[docs/ui-design-system.md](docs/ui-design-system.md)** — Frontend UI visual and motion design system (Windows 11 Fluent Design)

---

## License

MistyBerry is distributed under a custom license based on **MIT + NO CLAUDE License (MITNC-1.0)** (see [LICENSE](LICENSE) for full terms):

- Free for personal self-hosting, learning, and non-commercial research (subject to Section 2 `NO CLAUDE EXCLUSION`);
- **Commercial Use Requires Prior Contact**: Before any commercial use (including commercial product integration, SaaS/managed hosting, paid distribution, or for-profit enterprise production deployment), you **must contact the repository owner for prior written authorization**:
  - Repository Owner: [NorthHarborLab](https://github.com/NorthHarborLab)
  - Email: `hopeyan788@gmail.com`
