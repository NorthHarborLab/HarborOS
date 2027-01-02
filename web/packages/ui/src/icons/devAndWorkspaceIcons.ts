import { h } from "vue";
import type { MistyBerryIconDefinition } from "./mistyberryIconFactory";

export const devAndWorkspaceIconDefinitions: readonly MistyBerryIconDefinition[] = [
  // 1. MistyBerry Code (code-studio)
  {
    id: "mistyberry:code-studio",
    appId: "code-studio",
    label: "MistyBerry Code",
    menuKey: "dev.editor",
    palette: ["#2563EB", "#2563EB"],
    renderArtwork: () => [
      h("path", {
        d: "M25.2 21.8 14.2 32l11 10.2 3-3.2L20.7 32l7.5-7-3-3.2Z",
        fill: "#FFFFFF",
      }),
      h("path", {
        d: "M38.8 21.8 49.8 32l-11 10.2-3-3.2L43.3 32l-7.5-7 3-3.2Z",
        fill: "#FFFFFF",
      }),
      h("path", {
        d: "M33.2 19.5h4l-6.4 25h-4l6.4-25Z",
        fill: "#93C5FD",
      }),
    ],
  },

  // 2. MistyBerry Agent (dev-workbench)
  {
    id: "mistyberry:dev-workbench",
    appId: "dev-workbench",
    label: "MistyBerry Agent",
    menuKey: "dev.project",
    palette: ["#7C3AED", "#7C3AED"],
    renderArtwork: () => [
      h("rect", { x: "30.2", y: "13", width: "3.6", height: "7", rx: "1.8", fill: "#DDD6FE" }),
      h("circle", { cx: "32", cy: "13", r: "3", fill: "#DDD6FE" }),
      h("rect", { x: "11", y: "29", width: "4", height: "9", rx: "2", fill: "#C4B5FD" }),
      h("rect", { x: "49", y: "29", width: "4", height: "9", rx: "2", fill: "#C4B5FD" }),
      h("rect", { x: "15", y: "20", width: "34", height: "27", rx: "10", fill: "#FFFFFF" }),
      h("rect", { x: "20", y: "27", width: "24", height: "12", rx: "6", fill: "#7C3AED" }),
      h("circle", { cx: "26.5", cy: "33", r: "2.6", fill: "#FFFFFF" }),
      h("circle", { cx: "37.5", cy: "33", r: "2.6", fill: "#FFFFFF" }),
      h("path", {
        d: "M49 10c.4 3.4 2.1 5.1 5.5 5.5-3.4.4-5.1 2.1-5.5 5.5-.4-3.4-2.1-5.1-5.5-5.5 3.4-.4 5.1-2.1 5.5-5.5Z",
        fill: "#FDE68A",
      }),
    ],
  },

  // 3. MistyBerry DB (db-studio)
  {
    id: "mistyberry:db-studio",
    appId: "db-studio",
    label: "MistyBerry DB",
    menuKey: "dev.database",
    palette: ["#0D9488", "#0D9488"],
    renderArtwork: () => [
      // Bottom tier
      h("path", {
        d: "M16 39.4c0 2.8 7.2 5 16 5s16-2.2 16-5v6.8c0 2.8-7.2 5-16 5s-16-2.2-16-5v-6.8Z",
        fill: "#99F6E4",
      }),
      // Middle tier
      h("path", {
        d: "M16 28.2c0 2.8 7.2 5 16 5s16-2.2 16-5v7c0 2.8-7.2 5-16 5s-16-2.2-16-5v-7Z",
        fill: "#CCFBF1",
      }),
      // Top tier
      h("path", {
        d: "M16 17.5V24c0 2.8 7.2 5 16 5s16-2.2 16-5v-6.5H16Z",
        fill: "#FFFFFF",
      }),
      h("ellipse", { cx: "32", cy: "17.5", rx: "16", ry: "5", fill: "#FFFFFF" }),
      h("ellipse", { cx: "32", cy: "17.5", rx: "10.5", ry: "2.4", fill: "#CCFBF1" }),
    ],
  },

  // 4. MistyBerry ApiMan (api-client)
  {
    id: "mistyberry:api-client",
    appId: "api-client",
    label: "MistyBerry ApiMan",
    menuKey: "dev.api",
    palette: ["#F97316", "#F97316"],
    renderArtwork: () => [
      h("rect", {
        x: "14",
        y: "42",
        width: "11",
        height: "3.4",
        rx: "1.7",
        fill: "#FED7AA",
        transform: "rotate(-24 19.5 43.7)",
      }),
      h("rect", {
        x: "18",
        y: "48",
        width: "8",
        height: "3.2",
        rx: "1.6",
        fill: "#FED7AA",
        transform: "rotate(-24 22 49.6)",
      }),
      h("polygon", { points: "30,35 50,15 39,50", fill: "#FFEDD5" }),
      h("polygon", { points: "30,35 50,15 33.5,41.5", fill: "#FDBA74" }),
      h("polygon", { points: "14,29 50,15 30,35", fill: "#FFFFFF" }),
    ],
  },

  // 5. MistyBerry File (local-files)
  {
    id: "mistyberry:local-files",
    appId: "local-files",
    label: "MistyBerry File",
    menuKey: "storage.local-file",
    palette: ["#F59E0B", "#F59E0B"],
    renderArtwork: () => [
      h("path", {
        d: "M13 21a4 4 0 0 1 4-4h10.5a3 3 0 0 1 2.4 1.2L32 21h15a4 4 0 0 1 4 4v18a4 4 0 0 1-4 4H17a4 4 0 0 1-4-4V21Z",
        fill: "#FEF3C7",
      }),
      h("rect", { x: "13", y: "24.5", width: "38", height: "22.5", rx: "4.5", fill: "#FFFFFF" }),
      h("rect", { x: "25", y: "34.5", width: "14", height: "3.2", rx: "1.6", fill: "#F59E0B" }),
    ],
  },

  // 6. 任务管理 (task-management)
  {
    id: "mistyberry:task-management",
    appId: "task-management",
    label: "任务管理",
    menuKey: "task.schedule",
    palette: ["#4F46E5", "#4F46E5"],
    renderArtwork: () => [
      h("rect", { x: "14", y: "17", width: "36", height: "33", rx: "6", fill: "#FFFFFF" }),
      h("path", {
        d: "M14 23a6 6 0 0 1 6-6h24a6 6 0 0 1 6 6v4H14v-4Z",
        fill: "#C7D2FE",
      }),
      h("rect", { x: "21", y: "12.5", width: "4", height: "8.5", rx: "2", fill: "#FFFFFF" }),
      h("rect", { x: "39", y: "12.5", width: "4", height: "8.5", rx: "2", fill: "#FFFFFF" }),
      h("path", {
        d: "m24.5 38.5 5.3 5 10.7-11",
        stroke: "#4F46E5",
        "stroke-width": "4.2",
        "stroke-linecap": "round",
        "stroke-linejoin": "round",
        fill: "none",
      }),
    ],
  },

  // 7. MistyBerry Chat (mistyberry-chat)
  {
    id: "mistyberry:mistyberry-chat",
    appId: "mistyberry-chat",
    label: "MistyBerry Chat",
    palette: ["#3B82F6", "#3B82F6"],
    renderArtwork: () => [
      h("path", {
        d: "M27 14h20a5 5 0 0 1 5 5v11a5 5 0 0 1-5 5h-3l2.2 5.2-7-5.2H27a5 5 0 0 1-5-5V19a5 5 0 0 1 5-5Z",
        fill: "#93C5FD",
      }),
      h("path", {
        d: "M17 23h21a5.5 5.5 0 0 1 5.5 5.5v10A5.5 5.5 0 0 1 38 44H22.5L15 49.8l1.6-5.8H17a5.5 5.5 0 0 1-5.5-5.5v-10A5.5 5.5 0 0 1 17 23Z",
        fill: "#FFFFFF",
      }),
      h("circle", { cx: "21", cy: "33.5", r: "2.3", fill: "#3B82F6" }),
      h("circle", { cx: "27.5", cy: "33.5", r: "2.3", fill: "#3B82F6" }),
      h("circle", { cx: "34", cy: "33.5", r: "2.3", fill: "#3B82F6" }),
    ],
  },

  // 24. 密钥管理 (secret-management)
  {
    id: "mistyberry:secret-management",
    appId: "secret-management",
    label: "密钥管理",
    menuKey: "secret.vault",
    palette: ["#7E22CE", "#7E22CE"],
    renderArtwork: () => [
      h("g", { transform: "rotate(-45 32 32)" }, [
        h("rect", { x: "28", y: "29.2", width: "23", height: "5.6", rx: "2.8", fill: "#FFFFFF" }),
        h("rect", {
          x: "37.5",
          y: "33.5",
          width: "4.6",
          height: "7.5",
          rx: "1.8",
          fill: "#FDE68A",
        }),
        h("rect", {
          x: "44.5",
          y: "33.5",
          width: "4.6",
          height: "9.5",
          rx: "1.8",
          fill: "#FDE68A",
        }),
        h("circle", { cx: "21", cy: "32", r: "11", fill: "#FDE68A" }),
        h("circle", { cx: "21", cy: "32", r: "8.2", fill: "#FFFFFF" }),
        h("circle", { cx: "21", cy: "32", r: "3.6", fill: "#7E22CE" }),
      ]),
    ],
  },

  // 25. 系统审计 (system-audit)
  {
    id: "mistyberry:system-audit",
    appId: "system-audit",
    label: "系统审计",
    menuKey: "audit.system",
    palette: ["#0891B2", "#0891B2"],
    renderArtwork: () => [
      // Audit ledger dossier
      h("rect", { x: "13", y: "12", width: "32", height: "39", rx: "5.5", fill: "#FFFFFF" }),
      h("path", {
        d: "M13 17.5a5.5 5.5 0 0 1 5.5-5.5h21a5.5 5.5 0 0 1 5.5 5.5v3.5H13v-3.5Z",
        fill: "#A5F3FC",
      }),
      // Ledger record rows
      h("circle", { cx: "19.5", cy: "27.5", r: "2.2", fill: "#0891B2" }),
      h("rect", { x: "24.5", y: "26", width: "14.5", height: "3", rx: "1.5", fill: "#94A3B8" }),
      h("circle", { cx: "19.5", cy: "35.5", r: "2.2", fill: "#0891B2" }),
      h("rect", { x: "24.5", y: "34", width: "10", height: "3", rx: "1.5", fill: "#CBD5E1" }),
      h("rect", { x: "17.5", y: "42.5", width: "11", height: "3", rx: "1.5", fill: "#CBD5E1" }),
      // Inspection magnifying lens with verified check
      h("path", {
        d: "M44 43 51.5 50.5",
        stroke: "#A5F3FC",
        "stroke-width": "4.8",
        "stroke-linecap": "round",
      }),
      h("circle", { cx: "39", cy: "38", r: "12", fill: "#0891B2" }),
      h("circle", { cx: "39", cy: "38", r: "10", fill: "#FFFFFF" }),
      h("circle", { cx: "39", cy: "38", r: "6.6", fill: "#0891B2" }),
      h("path", {
        d: "m35.8 38.2 2.3 2.3 4.3-4.7",
        stroke: "#FFFFFF",
        "stroke-width": "2.4",
        "stroke-linecap": "round",
        "stroke-linejoin": "round",
        fill: "none",
      }),
    ],
  },

  // 26. AI 配置 (ai-settings)
  {
    id: "mistyberry:ai-settings",
    appId: "ai-settings",
    label: "AI 配置",
    menuKey: "ai.settings",
    palette: ["#475569", "#475569"],
    renderArtwork: () => [
      // Top slider rail and active segment
      h("rect", { x: "13", y: "21.5", width: "26", height: "5", rx: "2.5", fill: "#94A3B8" }),
      h("rect", { x: "13", y: "21.5", width: "13", height: "5", rx: "2.5", fill: "#FFFFFF" }),
      h("circle", { cx: "26", cy: "24", r: "5.5", fill: "#FFFFFF" }),
      h("circle", { cx: "26", cy: "24", r: "2.2", fill: "#475569" }),
      // Bottom slider rail and active segment
      h("rect", { x: "13", y: "38.5", width: "38", height: "5", rx: "2.5", fill: "#94A3B8" }),
      h("rect", { x: "13", y: "38.5", width: "25", height: "5", rx: "2.5", fill: "#93C5FD" }),
      h("circle", { cx: "38", cy: "41", r: "5.5", fill: "#FFFFFF" }),
      h("circle", { cx: "38", cy: "41", r: "2.2", fill: "#475569" }),
      // AI spark accent
      h("path", {
        d: "M47.5 13.5c.6 4.4 2.5 6.3 6.9 6.9-4.4.6-6.3 2.5-6.9 6.9-.6-4.4-2.5-6.3-6.9-6.9 4.4-.6 6.3-2.5 6.9-6.9Z",
        fill: "#FDE68A",
      }),
    ],
  },

  // 27. 调用与用量 (ai-invocations)
  {
    id: "mistyberry:ai-invocations",
    appId: "ai-invocations",
    label: "调用与用量",
    menuKey: "ai.invocation",
    palette: ["#9333EA", "#9333EA"],
    renderArtwork: () => [
      // Usage bar baseline
      h("rect", { x: "13", y: "47.5", width: "38", height: "3", rx: "1.5", fill: "#D8B4FE" }),
      // Ascending telemetry bars
      h("rect", { x: "15", y: "35", width: "6.5", height: "10.5", rx: "2", fill: "#E9D5FF" }),
      h("rect", { x: "24", y: "29", width: "6.5", height: "16.5", rx: "2", fill: "#FFFFFF" }),
      h("rect", { x: "33", y: "32", width: "6.5", height: "13.5", rx: "2", fill: "#E9D5FF" }),
      h("rect", { x: "42", y: "22", width: "6.5", height: "23.5", rx: "2", fill: "#FFFFFF" }),
      // Rising trend polyline and highlight node
      h("path", {
        d: "M17.5 26.5 27.2 19.5 36.2 22.5 46.5 13.5",
        stroke: "#FDE68A",
        "stroke-width": "3.6",
        "stroke-linecap": "round",
        "stroke-linejoin": "round",
        fill: "none",
      }),
      h("circle", { cx: "46.5", cy: "13.5", r: "3.4", fill: "#FDE68A" }),
    ],
  },

  // 28. 模型调试 (ai-playground)
  {
    id: "mistyberry:ai-playground",
    appId: "ai-playground",
    label: "模型调试",
    menuKey: "ai.model",
    palette: ["#0284C7", "#0284C7"],
    renderArtwork: () => [
      // Playground console card
      h("rect", { x: "12", y: "16", width: "38", height: "34", rx: "6", fill: "#FFFFFF" }),
      h("path", {
        d: "M12 22a6 6 0 0 1 6-6h26a6 6 0 0 1 6 6v3.5H12V22Z",
        fill: "#BAE6FD",
      }),
      h("circle", { cx: "18", cy: "20.8", r: "1.7", fill: "#0284C7" }),
      h("circle", { cx: "23.5", cy: "20.8", r: "1.7", fill: "#0284C7" }),
      // Prompt execution play triangle and output response bars
      h("path", {
        d: "M19 31.8c0-1.1 1.2-1.8 2.2-1.2l7.6 4.4c1 .6 1 2 0 2.6l-7.6 4.4c-1 .6-2.2-.1-2.2-1.2v-9Z",
        fill: "#0284C7",
      }),
      h("rect", { x: "32.5", y: "32", width: "11.5", height: "3.2", rx: "1.6", fill: "#0284C7" }),
      h("rect", { x: "32.5", y: "38.2", width: "8.5", height: "3.2", rx: "1.6", fill: "#7DD3FC" }),
      // AI spark badge
      h("circle", { cx: "48", cy: "16", r: "8", fill: "#0284C7" }),
      h("path", {
        d: "M48 9.8c.5 3.9 2.3 5.7 6.2 6.2-3.9.5-5.7 2.3-6.2 6.2-.5-3.9-2.3-5.7-6.2-6.2 3.9-.5 5.7-2.3 6.2-6.2Z",
        fill: "#FDE68A",
      }),
    ],
  },

  // 29. 用户管理 (user-management)
  {
    id: "mistyberry:user-management",
    appId: "user-management",
    label: "用户管理",
    menuKey: "identity.person",
    palette: ["#0F766E", "#0F766E"],
    renderArtwork: () => [
      // Secondary user silhouette
      h("circle", { cx: "41.5", cy: "24.5", r: "5.5", fill: "#99F6E4" }),
      h("path", {
        d: "M32 45.5c0-5.4 4.2-9.5 9.5-9.5s9.5 4.1 9.5 9.5c0 1.4-1.1 2.5-2.5 2.5h-14c-1.4 0-2.5-1.1-2.5-2.5Z",
        fill: "#99F6E4",
      }),
      // Cutout separation behind foreground user
      h("path", {
        d: "M11 47c0-7.5 5.8-13 13.5-13S38 39.5 38 47v3H11v-3Z",
        fill: "#0F766E",
      }),
      // Primary user silhouette
      h("circle", { cx: "24.5", cy: "22.5", r: "7.2", fill: "#FFFFFF" }),
      h("path", {
        d: "M13 46.5c0-6.2 5.1-10.8 11.5-10.8S36 40.3 36 46.5c0 1.7-1.3 3-3 3H16c-1.7 0-3-1.3-3-3Z",
        fill: "#FFFFFF",
      }),
    ],
  },

  // 30. 角色权限 (permission-management)
  {
    id: "mistyberry:permission-management",
    appId: "permission-management",
    label: "角色权限",
    menuKey: "identity.role",
    palette: ["#0F766E", "#0F766E"],
    renderArtwork: () => [
      h("path", { d: "M30 9 49 16v12c0 12-8 21-19 27C19 49 11 40 11 28V16Z", fill: "#99F6E4" }),
      h("path", { d: "M30 9v46C19 49 11 40 11 28V16Z", fill: "#FFFFFF" }),
      h("path", {
        d: "M32 34a9 9 0 1 1 0-6h15v10h-4v-4h-3v4h-4v-4Zm-9-6a3 3 0 1 0 0 6 3 3 0 0 0 0-6Z",
        "fill-rule": "evenodd",
        fill: "#0F766E",
      }),
    ],
  },

  // 31. 通知渠道 (notification-channels)
  {
    id: "mistyberry:notification-channels",
    appId: "notification-channels",
    label: "通知渠道",
    menuKey: "notification.channel",
    palette: ["#DB2777", "#DB2777"],
    renderArtwork: () => [
      // Megaphone handle and rear cap
      h("path", {
        d: "M15.5 37.5h5.8l2.2 10.2a2.3 2.3 0 0 1-2.2 2.8h-1.7a2.3 2.3 0 0 1-2.2-1.8l-1.9-11.2Z",
        fill: "#FBCFE8",
      }),
      h("rect", { x: "11", y: "25", width: "8.5", height: "14", rx: "4.25", fill: "#FBCFE8" }),
      // Main megaphone broadcast cone
      h("path", {
        d: "M17 25 36.5 16.5a2.4 2.4 0 0 1 3.5 2.2v26.6a2.4 2.4 0 0 1-3.5 2.2L17 39V25Z",
        fill: "#FFFFFF",
      }),
      // Multi-channel dispatch waves
      h("path", {
        d: "M44.5 25.5a9 9 0 0 1 0 13",
        stroke: "#FDE68A",
        "stroke-width": "3.6",
        "stroke-linecap": "round",
        fill: "none",
      }),
      h("path", {
        d: "M49 20.5a15.5 15.5 0 0 1 0 23",
        stroke: "#FBCFE8",
        "stroke-width": "3.6",
        "stroke-linecap": "round",
        fill: "none",
      }),
    ],
  },

  // 32. 对象存储 (object-storage)
  {
    id: "mistyberry:object-storage",
    appId: "object-storage",
    label: "对象存储",
    menuKey: "storage.bucket",
    palette: ["#0EA5E9", "#0EA5E9"],
    renderArtwork: () => [
      // Flat geometric cloud backdrop
      h("circle", { cx: "21.5", cy: "27.5", r: "8.5", fill: "#FFFFFF" }),
      h("circle", { cx: "32.5", cy: "21.5", r: "10.5", fill: "#FFFFFF" }),
      h("circle", { cx: "43.5", cy: "27.5", r: "7.5", fill: "#FFFFFF" }),
      h("rect", { x: "21.5", y: "25", width: "22", height: "11", fill: "#FFFFFF" }),
      // Tile-color cutout separating foreground object cube
      h("polygon", {
        points: "32,27.5 44.5,34.5 44.5,47.5 32,54.5 19.5,47.5 19.5,34.5",
        fill: "#0EA5E9",
      }),
      // Three-plane flat isometric object cube
      h("polygon", { points: "32,30 42,35.5 32,41 22,35.5", fill: "#FDE68A" }),
      h("polygon", { points: "22,35.5 32,41 32,52 22,46.5", fill: "#FFFFFF" }),
      h("polygon", { points: "42,35.5 32,41 32,52 42,46.5", fill: "#BAE6FD" }),
    ],
  },

  // 33. MistyBerry Browser (mistyberry-browser)
  {
    id: "mistyberry:mistyberry-browser",
    appId: "mistyberry-browser",
    label: "MistyBerry Browser",
    palette: ["#0E7490", "#0E7490"],
    renderArtwork: () => [
      // Outer compass dial ring
      h("circle", {
        cx: "32",
        cy: "32",
        r: "18.5",
        stroke: "#FFFFFF",
        "stroke-width": "4.2",
        fill: "none",
      }),
      // Cardinal dial tick accents
      h("rect", { x: "30.7", y: "18", width: "2.6", height: "4", rx: "1.3", fill: "#CFFAFE" }),
      h("rect", { x: "30.7", y: "42", width: "2.6", height: "4", rx: "1.3", fill: "#CFFAFE" }),
      h("rect", { x: "18", y: "30.7", width: "4", height: "2.6", rx: "1.3", fill: "#CFFAFE" }),
      h("rect", { x: "42", y: "30.7", width: "4", height: "2.6", rx: "1.3", fill: "#CFFAFE" }),
      // Bold diagonal two-tone compass needle
      h("polygon", { points: "42.5,21.5 35.8,35.8 28.2,28.2", fill: "#FDE68A" }),
      h("polygon", { points: "21.5,42.5 28.2,28.2 35.8,35.8", fill: "#67E8F9" }),
      // Center pin collar and core
      h("circle", { cx: "32", cy: "32", r: "3.4", fill: "#FFFFFF" }),
      h("circle", { cx: "32", cy: "32", r: "2", fill: "#0E7490" }),
    ],
  },

  // 34. 通知中心 (notification-center)
  {
    id: "mistyberry:notification-center",
    appId: "notification-center",
    label: "通知中心",
    menuKey: "notification.inbox",
    palette: ["#1D4ED8", "#1D4ED8"],
    renderArtwork: () => [
      // Bell top crown nub
      h("circle", { cx: "32", cy: "14.2", r: "3", fill: "#BFDBFE" }),
      // Smooth white bell body and flared rounded rim
      h("path", {
        d: "M32 15.5c-6.9 0-12.5 5.6-12.5 12.5v6.8c0 2.1-.9 4.1-2.5 5.5l-1.2 1c-1.4 1.2-.5 3.5 1.3 3.5h29.8c1.8 0 2.7-2.3 1.3-3.5l-1.2-1c-1.6-1.4-2.5-3.4-2.5-5.5V28c0-6.9-5.6-12.5-12.5-12.5Z",
        fill: "#FFFFFF",
      }),
      // Bottom clapper
      h("path", {
        d: "M26.5 46.8a5.5 5.5 0 0 0 11 0Z",
        fill: "#BFDBFE",
      }),
      // Tile-color cutout separating vivid unread badge dot
      h("circle", { cx: "43.5", cy: "19.5", r: "8.2", fill: "#1D4ED8" }),
      h("circle", { cx: "43.5", cy: "19.5", r: "5.5", fill: "#FB7185" }),
    ],
  },

  // 35. MistyBerry DevKit (mistyberry-devkit)
  {
    id: "mistyberry:mistyberry-devkit",
    appId: "mistyberry-devkit",
    label: "MistyBerry DevKit",
    palette: ["#4338CA", "#4338CA"],
    renderArtwork: () => [
      // Base SDK foundation block
      h("rect", { x: "13.5", y: "35", width: "35", height: "15.5", rx: "4.5", fill: "#FFFFFF" }),
      h("circle", { cx: "21", cy: "42.75", r: "2.3", fill: "#4338CA" }),
      h("rect", { x: "26.5", y: "41.25", width: "15.5", height: "3", rx: "1.5", fill: "#A5B4FC" }),
      // Top-left SDK module block
      h("rect", { x: "13.5", y: "15.5", width: "16", height: "16", rx: "4.5", fill: "#C7D2FE" }),
      // Slightly offset top-right plugin block
      h("rect", { x: "34.5", y: "13", width: "16", height: "16", rx: "4.5", fill: "#FDE68A" }),
      h("rect", { x: "38.5", y: "19.6", width: "8", height: "2.8", rx: "1.4", fill: "#4338CA" }),
      h("rect", { x: "41.1", y: "17", width: "2.8", height: "8", rx: "1.4", fill: "#4338CA" }),
    ],
  },
];
