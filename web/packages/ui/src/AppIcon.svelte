<script lang="ts">
  import {
    Activity,
    ArchiveRestore,
    BellRing,
    BrainCircuit,
    Calculator,
    Calendar,
    Clock,
    Flame,
    FolderOpen,
    GlobeLock,
    HardDrive,
    Info,
    KeyRound,
    Network,
    Package,
    PackagePlus,
    ScrollText,
    ServerCog,
    ShieldCheck,
    Sparkles,
    StickyNote,
    Terminal,
    UserCog,
    Users,
    AppWindow,
  } from "@lucide/svelte";

  interface Props {
    icon: string;
    size?: number;
    color?: string;
  }

  let { icon, size = 18, color }: Props = $props();

  const iconName = $derived(
    icon.startsWith("lucide:") ? icon.slice("lucide:".length) : icon.replace(/^harbor:/, ""),
  );
</script>

<span class="harbor-icon" style:color={color} style:width="{size}px" style:height="{size}px">
  {#if iconName === "calculator"}
    <Calculator {size} />
  {:else if iconName === "calendar"}
    <Calendar {size} />
  {:else if iconName === "sticky-note" || iconName === "memos"}
    <StickyNote {size} />
  {:else if iconName === "user-cog" || iconName === "personal-settings"}
    <UserCog {size} />
  {:else if iconName === "info" || iconName === "harbor-info"}
    <Info {size} />
  {:else if iconName === "package-plus" || iconName === "app-store"}
    <PackagePlus {size} />
  {:else if iconName === "users" || iconName === "user-admin"}
    <Users {size} />
  {:else if iconName === "key-round" || iconName === "secret-vault"}
    <KeyRound {size} />
  {:else if iconName === "shield-check" || iconName === "system-audit"}
    <ShieldCheck {size} />
  {:else if iconName === "clock" || iconName === "task-scheduler"}
    <Clock {size} />
  {:else if iconName === "bell-ring" || iconName === "notification-channels"}
    <BellRing {size} />
  {:else if iconName === "brain-circuit" || iconName === "ai-settings"}
    <BrainCircuit {size} />
  {:else if iconName === "sparkles" || iconName === "ai-playground"}
    <Sparkles {size} />
  {:else if iconName === "folder-open" || iconName === "harbor-file"}
    <FolderOpen {size} />
  {:else if iconName === "activity" || iconName === "harbor-resources"}
    <Activity {size} />
  {:else if iconName === "hard-drive" || iconName === "harbor-disks"}
    <HardDrive {size} />
  {:else if iconName === "server-cog" || iconName === "harbor-services"}
    <ServerCog {size} />
  {:else if iconName === "package" || iconName === "harbor-apt"}
    <Package {size} />
  {:else if iconName === "scroll-text" || iconName === "system-logs"}
    <ScrollText {size} />
  {:else if iconName === "terminal" || iconName === "harbor-terminal"}
    <Terminal {size} />
  {:else if iconName === "flame" || iconName === "harbor-fw"}
    <Flame {size} />
  {:else if iconName === "network" || iconName === "harbor-net"}
    <Network {size} />
  {:else if iconName === "globe-lock" || iconName === "harbor-gateway"}
    <GlobeLock {size} />
  {:else if iconName === "archive-restore" || iconName === "harbor-backup"}
    <ArchiveRestore {size} />
  {:else}
    <AppWindow {size} />
  {/if}
</span>

<style>
  .harbor-icon {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    flex: none;
  }
</style>
