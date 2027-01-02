import { h } from "vue";
import type { MistyBerryIconDefinition } from "./mistyberryIconFactory";

export const hostSystemIconDefinitions: readonly MistyBerryIconDefinition[] = [
  {
    id: "mistyberry:mistyberry-info",
    appId: "mistyberry-info",
    label: "MistyBerry Info",
    menuKey: "identity.security",
    palette: ["#4F46E5", "#4F46E5"],
    renderArtwork: () => [
      h("path", { d: "M32 10 51 17V29Q51 45 32 54Q13 45 13 29V17Z", fill: "#FFFFFF" }),
      h("path", { d: "M32 10 51 17V29Q51 45 32 54Z", fill: "#E0E7FF" }),
      h("circle", { cx: "32", cy: "22", r: "3.5", fill: "#4F46E5" }),
      h("path", { d: "M26 29H35V39H38V43H26V39H29V33H26Z", fill: "#4F46E5" }),
    ],
  },

  // 8. MistyBerry Apt (host-packages)
  {
    id: "mistyberry:host-packages",
    appId: "host-packages",
    label: "MistyBerry Apt",
    menuKey: "host.package",
    palette: ["#0EA5E9", "#0EA5E9"],
    renderArtwork: () => [
      h("polygon", { points: "32,12 49,21.5 32,31 15,21.5", fill: "#FFFFFF" }),
      h("polygon", { points: "14,23.2 31,32.7 31,51.5 14,42", fill: "#BAE6FD" }),
      h("polygon", { points: "50,23.2 33,32.7 33,51.5 50,42", fill: "#E0F2FE" }),
      h("polygon", {
        points: "23.5,16.7 27.5,14.5 41.5,25.7 37.5,27.9",
        fill: "#0EA5E9",
        "fill-opacity": "0.28",
      }),
    ],
  },

  // 9. MistyBerry Resources (host-monitor)
  {
    id: "mistyberry:host-monitor",
    appId: "host-monitor",
    label: "MistyBerry Resources",
    menuKey: "host.monitor",
    palette: ["#10B981", "#10B981"],
    renderArtwork: () => [
      h("rect", { x: "14", y: "35", width: "7", height: "13", rx: "2.5", fill: "#A7F3D0" }),
      h("rect", { x: "24.5", y: "26", width: "7", height: "22", rx: "2.5", fill: "#D1FAE5" }),
      h("rect", { x: "35", y: "16", width: "7", height: "32", rx: "2.5", fill: "#FFFFFF" }),
      h("rect", { x: "45.5", y: "29", width: "7", height: "19", rx: "2.5", fill: "#A7F3D0" }),
      h("rect", { x: "13", y: "50", width: "38", height: "2.6", rx: "1.3", fill: "#FFFFFF" }),
    ],
  },

  // 10. MistyBerry Services (host-services)
  {
    id: "mistyberry:host-services",
    appId: "host-services",
    label: "MistyBerry Services",
    menuKey: "host.service",
    palette: ["#6366F1", "#6366F1"],
    renderArtwork: () => [
      h("rect", { x: "13", y: "16", width: "38", height: "13.5", rx: "4", fill: "#FFFFFF" }),
      h("circle", { cx: "20", cy: "22.75", r: "2.6", fill: "#34D399" }),
      h("rect", { x: "28", y: "21.25", width: "17", height: "3", rx: "1.5", fill: "#C7D2FE" }),
      h("rect", { x: "13", y: "34.5", width: "38", height: "13.5", rx: "4", fill: "#E0E7FF" }),
      h("circle", { cx: "20", cy: "41.25", r: "2.6", fill: "#6366F1" }),
      h("rect", { x: "28", y: "39.75", width: "17", height: "3", rx: "1.5", fill: "#A5B4FC" }),
    ],
  },

  // 11. MistyBerry Container (host-docker)
  {
    id: "mistyberry:host-docker",
    appId: "host-docker",
    label: "MistyBerry Container",
    menuKey: "host.docker",
    palette: ["#0284C7", "#0284C7"],
    renderArtwork: () => [
      h("rect", { x: "21", y: "17", width: "9.5", height: "8.5", rx: "2", fill: "#BAE6FD" }),
      h("rect", { x: "33", y: "17", width: "9.5", height: "8.5", rx: "2", fill: "#FFFFFF" }),
      h("rect", { x: "15", y: "28", width: "9.5", height: "8.5", rx: "2", fill: "#FFFFFF" }),
      h("rect", { x: "27", y: "28", width: "9.5", height: "8.5", rx: "2", fill: "#BAE6FD" }),
      h("rect", { x: "39", y: "28", width: "9.5", height: "8.5", rx: "2", fill: "#FFFFFF" }),
      h("path", {
        d: "M12 40h40c-1 6-6 9.5-13 9.5H25c-7 0-12-3.5-13-9.5Z",
        fill: "#FFFFFF",
      }),
      h("circle", { cx: "43", cy: "44.5", r: "2", fill: "#0284C7" }),
    ],
  },

  // 12. MistyBerry Backup (host-backup)
  {
    id: "mistyberry:host-backup",
    appId: "host-backup",
    label: "MistyBerry Backup",
    menuKey: "host.backup",
    palette: ["#EA580C", "#EA580C"],
    renderArtwork: () => [
      h("path", {
        d: "M32 16a16 16 0 1 1-13.8 8",
        stroke: "#FFFFFF",
        "stroke-width": "5.2",
        "stroke-linecap": "round",
        fill: "none",
      }),
      h("polygon", { points: "14,17 14,28.5 25,25.5", fill: "#FFFFFF" }),
      h("circle", { cx: "32", cy: "32", r: "7.5", fill: "#FED7AA" }),
      h("circle", { cx: "32", cy: "32", r: "2.5", fill: "#EA580C" }),
    ],
  },

  // 13. 系统日志 (host-logs)
  {
    id: "mistyberry:host-logs",
    appId: "host-logs",
    label: "系统日志",
    menuKey: "host.logs",
    palette: ["#D97706", "#D97706"],
    renderArtwork: () => [
      h("path", {
        d: "M18.5 12H39l10 10v26.5a3.5 3.5 0 0 1-3.5 3.5h-27a3.5 3.5 0 0 1-3.5-3.5v-33a3.5 3.5 0 0 1 3.5-3.5Z",
        fill: "#FFFFFF",
      }),
      h("path", { d: "M39 12v7.5a2.5 2.5 0 0 0 2.5 2.5H49L39 12Z", fill: "#FDE68A" }),
      h("rect", { x: "20", y: "27", width: "6", height: "4", rx: "2", fill: "#0EA5E9" }),
      h("rect", { x: "29", y: "27.5", width: "15", height: "3", rx: "1.5", fill: "#CBD5E1" }),
      h("rect", { x: "20", y: "35", width: "6", height: "4", rx: "2", fill: "#F59E0B" }),
      h("rect", { x: "29", y: "35.5", width: "12", height: "3", rx: "1.5", fill: "#CBD5E1" }),
      h("rect", { x: "20", y: "43", width: "6", height: "4", rx: "2", fill: "#EF4444" }),
      h("rect", { x: "29", y: "43.5", width: "14", height: "3", rx: "1.5", fill: "#CBD5E1" }),
    ],
  },

  // 14. MistyBerry Terminal (host-terminal)
  {
    id: "mistyberry:host-terminal",
    appId: "host-terminal",
    label: "MistyBerry Terminal",
    menuKey: "host.terminal",
    palette: ["#1E293B", "#1E293B"],
    renderArtwork: () => [
      h("path", {
        d: "M17 22.5 29.5 32 17 41.5",
        stroke: "#34D399",
        "stroke-width": "5.2",
        "stroke-linecap": "round",
        "stroke-linejoin": "round",
        fill: "none",
      }),
      h("rect", { x: "34", y: "38.5", width: "14", height: "5", rx: "2.5", fill: "#FFFFFF" }),
    ],
  },

  // 15. MistyBerry FW (host-firewall)
  {
    id: "mistyberry:host-firewall",
    appId: "host-firewall",
    label: "MistyBerry FW",
    menuKey: "host.firewall",
    palette: ["#DC2626", "#DC2626"],
    renderArtwork: () => [
      h("path", {
        d: "M32 12 15 18.5v13c0 10.5 7.2 17.9 17 21.3V12Z",
        fill: "#FFFFFF",
      }),
      h("path", {
        d: "M32 12 49 18.5v13c0 10.5-7.2 17.9-17 21.3V12Z",
        fill: "#FECACA",
      }),
      h("circle", { cx: "32", cy: "29.5", r: "3.8", fill: "#DC2626" }),
      h("path", { d: "M29.8 31.5h4.4l1 9h-6.4l1-9Z", fill: "#DC2626" }),
    ],
  },

  // 16. MistyBerry Net (host-ports)
  {
    id: "mistyberry:host-ports",
    appId: "host-ports",
    label: "MistyBerry Net",
    menuKey: "host.ports",
    palette: ["#0369A1", "#0369A1"],
    renderArtwork: () => [
      h("circle", {
        cx: "32",
        cy: "32",
        r: "17",
        stroke: "#7DD3FC",
        "stroke-width": "2.8",
        fill: "none",
      }),
      h("path", {
        d: "M32 32V15M32 32l14.7 8.5M32 32 17.3 40.5",
        stroke: "#BAE6FD",
        "stroke-width": "3",
        "stroke-linecap": "round",
      }),
      h("circle", { cx: "32", cy: "15", r: "4.2", fill: "#FFFFFF" }),
      h("circle", { cx: "46.7", cy: "40.5", r: "4.2", fill: "#FFFFFF" }),
      h("circle", { cx: "17.3", cy: "40.5", r: "4.2", fill: "#FFFFFF" }),
      h("circle", { cx: "32", cy: "32", r: "6", fill: "#FFFFFF" }),
      h("circle", { cx: "32", cy: "32", r: "2.5", fill: "#0369A1" }),
    ],
  },

  // 17. MistyBerry Gateway (host-gateway)
  {
    id: "mistyberry:host-gateway",
    appId: "host-gateway",
    label: "MistyBerry Gateway",
    menuKey: "host.gateway",
    palette: ["#059669", "#059669"],
    renderArtwork: () => [
      h("path", {
        d: "M16 49V31a16 16 0 0 1 32 0v18h-7V31a9 9 0 0 0-18 0v18h-7Z",
        fill: "#FFFFFF",
      }),
      h("rect", { x: "22", y: "35.8", width: "13", height: "4.4", rx: "2.2", fill: "#A7F3D0" }),
      h("polygon", { points: "33.5,31.5 41.5,38 33.5,44.5", fill: "#A7F3D0" }),
    ],
  },

  // 18. MistyBerry Ladder (host-ladder)
  {
    id: "mistyberry:host-ladder",
    appId: "host-ladder",
    label: "MistyBerry Ladder",
    menuKey: "host.ladder",
    palette: ["#DB2777", "#DB2777"],
    renderArtwork: () => [
      h("g", { transform: "rotate(24 32 32)" }, [
        h("rect", { x: "25.5", y: "17.5", width: "13", height: "3.8", rx: "1.9", fill: "#FBCFE8" }),
        h("rect", { x: "25.5", y: "26", width: "13", height: "3.8", rx: "1.9", fill: "#FBCFE8" }),
        h("rect", { x: "25.5", y: "34.5", width: "13", height: "3.8", rx: "1.9", fill: "#FBCFE8" }),
        h("rect", { x: "25.5", y: "43", width: "13", height: "3.8", rx: "1.9", fill: "#FBCFE8" }),
        h("rect", { x: "22.5", y: "11", width: "4.4", height: "42", rx: "2.2", fill: "#FFFFFF" }),
        h("rect", { x: "37.1", y: "11", width: "4.4", height: "42", rx: "2.2", fill: "#FFFFFF" }),
      ]),
    ],
  },

  // 19. MistyBerry Disks (host-disks)
  {
    id: "mistyberry:host-disks",
    appId: "host-disks",
    label: "MistyBerry Disks",
    menuKey: "host.disk",
    palette: ["#0D9488", "#0D9488"],
    renderArtwork: () => [
      h("rect", { x: "14", y: "14", width: "36", height: "16", rx: "4", fill: "#FFFFFF" }),
      h("circle", { cx: "21", cy: "22", r: "2.6", fill: "#0D9488" }),
      h("rect", { x: "27", y: "20.5", width: "17", height: "3", rx: "1.5", fill: "#99F6E4" }),
      h("rect", { x: "14", y: "34", width: "36", height: "16", rx: "4", fill: "#CCFBF1" }),
      h("circle", { cx: "21", cy: "42", r: "2.6", fill: "#0F766E" }),
      h("rect", { x: "27", y: "40.5", width: "17", height: "3", rx: "1.5", fill: "#5EEAD4" }),
    ],
  },
];
