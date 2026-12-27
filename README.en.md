<div align="center">

<img src="web/apps/shell/public/login-assets/harbor-mark.png" alt="HarborOS Logo" width="84" />

# HarborOS

**Turn any Linux server into a native microkernel Web Desktop and full-stack developer workstation**

[简体中文](README.md) · **English**

[![.NET 11 Native AOT](https://img.shields.io/badge/.NET%2011-Native%20AOT-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![Vue 3](https://img.shields.io/badge/Vue%203-Pinia%20%2B%20Fluent%20UI-42B883?style=flat-square&logo=vuedotjs)](https://vuejs.org/)
[![SQLite WAL](https://img.shields.io/badge/Storage-Embedded%20SQLite%20WAL-003B57?style=flat-square&logo=sqlite)](https://www.sqlite.org/)
[![Linux](https://img.shields.io/badge/OS-Debian%20%2F%20Ubuntu%20x64-E95420?style=flat-square&logo=linux)](#quick-start)
[![License](https://img.shields.io/badge/License-MITNC--1.0%20%2B%20Commercial%20Notice-0067C0?style=flat-square)](LICENSE)

<br />

<img src="docs/screenshots/desktop-hero.png" alt="HarborOS Dark Desktop and Start Menu" width="100%" />

</div>

---

## What is HarborOS?

**HarborOS** is a **Linux-native microkernel Web OS** built for developers and self-hosted servers.

Instead of being another server control panel, HarborOS pairs a **100% `.NET 11` Native AOT** single-binary microkernel and privileged host daemon with a **Windows 11 Fluent multi-window desktop**, a **signed `.hpkg` full-stack package ecosystem**, and built-in suites covering **Linux ops, file & object storage, Docker, databases, API debugging, a Monaco IDE, and AI coding**.

Access it instantly over LAN or WAN at `http://<server-ip>:81`, or optionally turn a minimal Debian host into a **boot-to-desktop Chromium Kiosk workstation** with one command.

---

## Key Highlights

| Area | Capabilities |
| --- | --- |
| **Zero-Reflection Native AOT Microkernel** | Both `harbor-kernel` and `harbor-host-agent` compile to native single-file Linux binaries with `.NET 11` Native AOT. Uses 5 embedded local SQLite (WAL) databases with zero external DB dependencies and minimal idle memory footprint. |
| **True OS-Grade Desktop Shell** | Vue 3 + Pinia + GSAP compositor animations; light/dark themes, custom accent colors & wallpapers, window snapping/pinning/minimizing, `Ctrl+K` command palette, desktop widgets, mouse Back/Forward navigation guard, and live `zh-CN` / `en-US` switching without reload. |
| **`.hpkg` Full-Stack Package Ecosystem** | System and third-party apps ship as Ed25519-signed `.hpkg` bundles with automatic APT dependency preflight & installation, capability grants, widgets, and file handlers. App backends communicate over dual Unix Domain Sockets with **~20ms on-demand wake and 0 MB idle sleep**. |
| **3-Origin Physical Isolation & Raw-IP Friendly** | `:81` (Shell & controlled gateway), `:82` (cross-origin read-only package sandbox stripping cookies/auth headers), and `:83` (60-second single-use encrypted ticket dev preview proxy). Origins derive dynamically from request `Host` and work cleanly over plain `http://<IP>`. |
| **Native Linux Identity & Hardware Security** | Authenticates directly against Linux PAM accounts with TOTP MFA, optional hardware **TPM 2.0** key protection, short-lived Sudo elevation, 30-second anti-lockout firewall rollback, monthly rolling audit databases, and tiered notifications (Webhook / SMTP / Telegram). |
| **Headless Service + Optional Boot-to-Desktop** | Runs headless via `systemd` by default with zero X11/Wayland requirements. Optionally install a minimal `Debian + Xorg/Wayland + Chromium` kiosk session on the same machine. |

---

## Screenshots

<table>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/software-center.png" alt="Software Center and .hpkg Ecosystem" />
      <p align="center"><b>Software Center (.hpkg Ecosystem)</b><br />Signature verification, capability grants & live wake/sleep lifecycle</p>
    </td>
    <td width="50%">
      <img src="docs/screenshots/resource-monitor.png" alt="Harbor Resources Monitor" />
      <p align="center"><b>Harbor Resources</b><br />Live CPU, memory, disk, network & process telemetry via HostAgent</p>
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
      <img src="docs/screenshots/login-screen.png" alt="HarborOS Login Screen" width="76%" />
      <p align="center"><b>Login Screen</b> · Native Linux PAM authentication with TOTP MFA and one-click theme toggle</p>
    </td>
  </tr>
</table>

---

## Built-In Suites & Official `.hpkg` Ecosystem

### 1. Seven Official Full-Stack Productivity Apps (Standalone `.hpkg`)

Install on demand; each backend wakes in milliseconds and sleeps to 0 MB when idle:

| App | Highlights |
| --- | --- |
| **Harbor Code** | Full-stack code studio: Monaco multi-tab editor, shared workspace write locks, full-text search & Git |
| **Harbor Agent** | AI coding workbench: integrates with OS AI routing & CLI agents, reviews diffs, manages Git & terminals |
| **Harbor Docker** | Container & Compose manager: containers, images, networks, volumes, live log streaming & interactive exec |
| **Harbor DB** | Multi-engine database studio: SQLite, PostgreSQL, MySQL & Redis explorer, SQL runner & key-value editor |
| **Harbor ApiMan** | API workbench: collections, environments, HTTP / SSE / WebSocket debugging & `.http` import/export |
| **Harbor Ladder** | Host traffic routing: rule sets, node subscriptions, DNS probing & controlled TUN proxy orchestration |
| **Harbor DevKit** | Official full-stack SDK reference package demonstrating private storage, widgets, file handlers & OS bridges |

### 2. Twenty-Two Built-In System Apps (Protected System `.hpkg` with Upgrade & Factory Rollback)

- **Files & Storage**: `Harbor File` (host file browser, archive extraction & mounted cloud buckets), `Object Storage` (S3 / R2 / MinIO / OSS providers & buckets), `Harbor Disks` (partitions, mounts, SMART, LUKS2 & RAID), `Harbor Backup` (encrypted online 5-DB archives & verification)
- **Host Ops & Networking**: `Harbor Terminal` (local & SSH PTY + SFTP), `Harbor Resources`, `Harbor Services` (systemd units & journald), `Harbor Apt` (APT package manager), `Harbor FW` (iptables with 30s auto-rollback), `Harbor Gateway` (reverse proxy), `Harbor Net` (listening ports & `:83` dev preview), `System Logs`
- **AI & Automation**: `AI Settings` (multi-provider routing & pricing), `AI Playground`, `AI Usage` (ledger & quota widget), `Task Scheduler` (Cron jobs)
- **Governance & Security**: `Software Center`, `User Management` (accounts, Sudo & per-app grants), `Secret Vault` (encrypted secrets & app allowlists), `System Audit` (monthly rolling audit store), `Notifications`, `Notification Channels` (Webhook / SMTP / Telegram)
- **Desktop Built-Ins**: `Calculator`, `Calendar`, `Memos (with scheduled reminders)`

---

## Architecture

```mermaid
flowchart TB
    Browser["Browser / Kiosk Chromium"]
    Kernel["harbor-kernel (.NET 11 Native AOT)"]
    DBs["5 Embedded SQLite WAL DBs (core / secrets / ops / ai / audit)"]
    Agent["harbor-host-agent (PTY / Disks / iptables / systemd / APT)"]
    Apps["Full-Stack .hpkg Apps (Harbor Code / Agent / Docker / DB / ApiMan)"]

    Browser -->|Port 81 Shell & Controlled Gateway| Kernel
    Browser -->|Port 82 Cross-Origin Read-Only Sandbox| Kernel
    Browser -->|Port 83 Encrypted Ticket Dev Preview| Kernel

    Kernel -->|SQLite WAL| DBs
    Kernel -->|Unix Socket| Agent
    Kernel <-->|Dual UDS 20ms Wake & Idle Sleep| Apps
```

### Three-Origin Ports

| Port | Origin Role | Purpose |
| --- | --- | --- |
| `:81` | **Shell & API** | Vue 3 desktop shell, authentication, system APIs & controlled `.hpkg` gateway |
| `:82` | **Package Sandbox** | Cross-origin read-only static host for all system and third-party `.hpkg` frontends (strips cookies/auth) |
| `:83` | **Dev Preview** | Local dev server HTTP / WebSocket HMR preview proxy via 60s single-use encrypted tickets |

---

## Quick Start

### Prerequisites

- **OS**: Debian 12 / 13 or Ubuntu 22.04 / 24.04 (`linux-x64`)
- **Build Toolchain**: `.NET 11 SDK`, `Node.js 24+`, `pnpm 10+`, `clang` & `zlib1g-dev` (for Native AOT linking)

### 1. Full Build & Verification

```bash
git clone https://github.com/NorthHarborLab/HarborOS.git
cd HarborOS

# Runs C# Roslyn guards, Vue 3 typecheck/tests/build, 22 system apps, .NET tests, Native AOT publish & 7 .hpkg builds
bash scripts/verify/verify-harbor-os.sh
```

### 2. Start HarborOS (LAN / Remote IP Ready)

```bash
bash scripts/dev/start-harbor-os.sh
```

Open `http://<server-ip>:81` (or `http://127.0.0.1:81`) in your browser and sign in with your Linux account.

### 3. Optional: Boot-to-Desktop Kiosk Mode

To turn a minimal Debian machine into a dedicated boot-to-desktop HarborOS workstation:

```bash
# Supports xorg (Xorg + Openbox + Chromium) or wayland (Cage + Chromium)
sudo bash deploy/kiosk-optional/install-debian-kiosk.sh wayland
```

---

## Repository Layout

| Directory | Description |
| --- | --- |
| `kernel/` | T0 Native AOT core (`Harbor.Kernel`, `Harbor.HostAgent`, `Harbor.HostBridge`, `Harbor.Sqlite`, `Harbor.Crypto`) |
| `sdk/` | `Harbor.AppSdk` for full-stack `.hpkg` apps and `Harbor.Packager` (Ed25519 signing CLI) |
| `web/` | Vue 3 Desktop Shell (`apps/shell`), shared UI/contracts/SDK/storage packages (`packages/*`) & Playwright tests |
| `apps/system/` | 22 built-in system `.hpkg` packages and build scripts |
| `apps/harbor-*/` | 7 physically isolated official full-stack `.hpkg` apps (`harbor-code`, `harbor-agent`, `harbor-docker`, `harbor-db`, `harbor-apiman`, `harbor-ladder`, `harbor-devkit`) |
| `deploy/` | `systemd` service units and optional `kiosk-optional/` Debian desktop installer |
| `tests/` | Kernel, SQLite migration, cryptography, 3-origin gateway & `.hpkg` runtime tests |
| `docs/` | [Documentation Index](docs/README.md), [Engineering Handbook](docs/engineering.md) & [UI Design System](docs/ui-design-system.md) |
| `AGENT.md` | Engineering standards, Native AOT rules & verification gates |
| `AGENTS.md` | AI agent entry point and collaboration rules |

---

## Documentation Index

See [docs/README.md](docs/README.md) for the full index:

- **[AGENT.md](AGENT.md)** — Authoritative engineering standards and architectural rules
- **[AGENTS.md](AGENTS.md)** — AI agent reading order and workflow guidelines
- **[docs/engineering.md](docs/engineering.md)** — Engineering, `.hpkg`/SDK lockfile, security & deployment handbook
- **[docs/ui-design-system.md](docs/ui-design-system.md)** — Frontend UI visual and motion design system (Windows 11 Fluent Design)

---

## License

HarborOS is distributed under a custom license based on **MIT + NO CLAUDE License (MITNC-1.0)** (see [LICENSE](LICENSE) for full terms):

- Free for personal self-hosting, learning, and non-commercial research (subject to Section 2 `NO CLAUDE EXCLUSION`);
- **Commercial Use Requires Prior Contact**: Before any commercial use (including commercial product integration, SaaS/managed hosting, paid distribution, or for-profit enterprise production deployment), you **must contact the repository owner for prior written authorization**:
  - Repository Owner: [NorthHarborLab](https://github.com/NorthHarborLab)
  - Email: `hopeyan788@gmail.com`
