import { h } from "vue";
import type { MistyBerryIconDefinition } from "./mistyberryIconFactory";

export const builtinUtilityIconDefinitions: readonly MistyBerryIconDefinition[] = [
  // 19. 计算器 (builtin-calculator)
  {
    id: "mistyberry:builtin-calculator",
    appId: "builtin-calculator",
    label: "计算器",
    palette: ["#334155", "#334155"],
    renderArtwork: () => [
      h("rect", { x: "15", y: "13", width: "34", height: "11", rx: "3.5", fill: "#FFFFFF" }),
      h("rect", { x: "32", y: "16.8", width: "12.5", height: "3.4", rx: "1.7", fill: "#334155" }),
      h("rect", { x: "15", y: "28", width: "9.5", height: "9.5", rx: "2.8", fill: "#CBD5E1" }),
      h("rect", { x: "27.25", y: "28", width: "9.5", height: "9.5", rx: "2.8", fill: "#CBD5E1" }),
      h("rect", { x: "15", y: "40.5", width: "9.5", height: "9.5", rx: "2.8", fill: "#CBD5E1" }),
      h("rect", {
        x: "27.25",
        y: "40.5",
        width: "9.5",
        height: "9.5",
        rx: "2.8",
        fill: "#CBD5E1",
      }),
      h("rect", { x: "39.5", y: "28", width: "9.5", height: "22", rx: "2.8", fill: "#F59E0B" }),
      h("rect", { x: "41.5", y: "36.2", width: "5.5", height: "2.2", rx: "1.1", fill: "#FFFFFF" }),
      h("rect", { x: "41.5", y: "40.2", width: "5.5", height: "2.2", rx: "1.1", fill: "#FFFFFF" }),
    ],
  },

  // 20. 日历 (builtin-calendar)
  {
    id: "mistyberry:builtin-calendar",
    appId: "builtin-calendar",
    label: "日历",
    palette: ["#EF4444", "#EF4444"],
    renderArtwork: () => [
      h("rect", { x: "13", y: "17", width: "38", height: "34", rx: "6", fill: "#FFFFFF" }),
      h("path", {
        d: "M13 23a6 6 0 0 1 6-6h26a6 6 0 0 1 6 6v4H13v-4Z",
        fill: "#FECACA",
      }),
      h("rect", { x: "20.5", y: "12", width: "4.2", height: "8.5", rx: "2.1", fill: "#FFFFFF" }),
      h("rect", { x: "39.3", y: "12", width: "4.2", height: "8.5", rx: "2.1", fill: "#FFFFFF" }),
      h("rect", { x: "18.5", y: "31", width: "6", height: "5.5", rx: "1.8", fill: "#FCA5A5" }),
      h("rect", { x: "29", y: "31", width: "6", height: "5.5", rx: "1.8", fill: "#FCA5A5" }),
      h("rect", { x: "39.5", y: "31", width: "6", height: "5.5", rx: "1.8", fill: "#FCA5A5" }),
      h("rect", { x: "18.5", y: "40", width: "6", height: "5.5", rx: "1.8", fill: "#FCA5A5" }),
      h("rect", { x: "29", y: "40", width: "6", height: "5.5", rx: "1.8", fill: "#EF4444" }),
      h("rect", { x: "39.5", y: "40", width: "6", height: "5.5", rx: "1.8", fill: "#FCA5A5" }),
    ],
  },

  // 21. 备忘列表 (builtin-memos)
  {
    id: "mistyberry:builtin-memos",
    appId: "builtin-memos",
    label: "备忘列表",
    palette: ["#F59E0B", "#F59E0B"],
    renderArtwork: () => [
      h("rect", { x: "14", y: "13", width: "36", height: "38", rx: "6", fill: "#FFFFFF" }),
      h("path", {
        d: "M14 19a6 6 0 0 1 6-6h24a6 6 0 0 1 6 6v2.5H14V19Z",
        fill: "#FDE68A",
      }),
      h("rect", { x: "19", y: "26", width: "7", height: "7", rx: "2", fill: "#F59E0B" }),
      h("path", {
        d: "m20.8 29.6 1.3 1.3 2.5-2.6",
        stroke: "#FFFFFF",
        "stroke-width": "1.8",
        "stroke-linecap": "round",
        "stroke-linejoin": "round",
        fill: "none",
      }),
      h("rect", { x: "29.5", y: "27.8", width: "15", height: "3.4", rx: "1.7", fill: "#94A3B8" }),
      h("rect", { x: "19", y: "36.5", width: "7", height: "7", rx: "2", fill: "#F59E0B" }),
      h("path", {
        d: "m20.8 40.1 1.3 1.3 2.5-2.6",
        stroke: "#FFFFFF",
        "stroke-width": "1.8",
        "stroke-linecap": "round",
        "stroke-linejoin": "round",
        fill: "none",
      }),
      h("rect", { x: "29.5", y: "38.3", width: "12", height: "3.4", rx: "1.7", fill: "#CBD5E1" }),
    ],
  },

  // 22. 软件中心 (builtin-package-manager)
  {
    id: "mistyberry:builtin-package-manager",
    appId: "builtin-package-manager",
    label: "软件中心",
    palette: ["#2563EB", "#2563EB"],
    renderArtwork: () => [
      // Shopping bag handle arch
      h("path", {
        d: "M24.5 24v-4.5a7.5 7.5 0 0 1 15 0V24",
        stroke: "#BFDBFE",
        "stroke-width": "4.2",
        "stroke-linecap": "round",
        fill: "none",
      }),
      // White rounded shopping bag body
      h("path", {
        d: "M20 21.5H44Q48 21.5 48.4 25.5L50.1 47Q50.5 51.5 46 51.5H18Q13.5 51.5 13.9 47L15.6 25.5Q16 21.5 20 21.5Z",
        fill: "#FFFFFF",
      }),
      // Subtle top handle rivet dots
      h("circle", { cx: "24.5", cy: "25.8", r: "1.6", fill: "#60A5FA" }),
      h("circle", { cx: "39.5", cy: "25.8", r: "1.6", fill: "#60A5FA" }),
      // 2x2 mini app-tile emblem inside bag
      h("rect", { x: "23.4", y: "30.2", width: "7.4", height: "7.4", rx: "2", fill: "#60A5FA" }),
      h("rect", { x: "23.4", y: "39.8", width: "7.4", height: "7.4", rx: "2", fill: "#2563EB" }),
      h("rect", { x: "33.2", y: "39.8", width: "7.4", height: "7.4", rx: "2", fill: "#60A5FA" }),
      h("rect", {
        x: "33.7",
        y: "29.5",
        width: "7.2",
        height: "7.2",
        rx: "2",
        fill: "#2563EB",
        transform: "rotate(12 37.3 33.1)",
      }),
    ],
  },

  // 23. 锁屏 (builtin-lock)
  {
    id: "mistyberry:builtin-lock",
    appId: "builtin-lock",
    label: "锁屏",
    palette: ["#0D9488", "#0D9488"],
    renderArtwork: () => [
      h("path", {
        d: "M22 29v-7a10 10 0 0 1 20 0v7",
        stroke: "#99F6E4",
        "stroke-width": "5.2",
        fill: "none",
      }),
      h("rect", { x: "15", y: "28", width: "34", height: "23", rx: "6", fill: "#FFFFFF" }),
      h("circle", { cx: "32", cy: "38", r: "3.2", fill: "#0D9488" }),
      h("rect", { x: "30.4", y: "39", width: "3.2", height: "5.5", rx: "1.4", fill: "#0D9488" }),
    ],
  },
];
