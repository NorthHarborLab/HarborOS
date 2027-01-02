import { h } from "vue";
import type { MistyBerryIconDefinition } from "./mistyberryIconFactory";

export const hostNetworkIconDefinition: MistyBerryIconDefinition = {
  id: "mistyberry:host-network",
  appId: "host-network",
  label: "MistyBerry NIC",
  menuKey: "host.network",
  palette: ["#0E7490", "#0E7490"],
  renderArtwork: () => [
    // Layer 1: Physical NIC card body, RJ45 port cutout, gold-finger pins & PCIe edge contacts
    h("rect", { x: "11", y: "14", width: "32", height: "25", rx: "4", fill: "#FFFFFF" }),
    h("rect", { x: "16", y: "19", width: "22", height: "13", rx: "2", fill: "#0E7490" }),
    h("rect", { x: "19", y: "19", width: "2.4", height: "6.5", rx: "1", fill: "#FBBF24" }),
    h("rect", { x: "23.4", y: "19", width: "2.4", height: "6.5", rx: "1", fill: "#FBBF24" }),
    h("rect", { x: "27.8", y: "19", width: "2.4", height: "6.5", rx: "1", fill: "#FBBF24" }),
    h("rect", { x: "32.2", y: "19", width: "2.4", height: "6.5", rx: "1", fill: "#FBBF24" }),
    h("rect", { x: "15", y: "41", width: "5", height: "5.5", rx: "1.2", fill: "#A5F3FC" }),
    h("rect", { x: "22", y: "41", width: "5", height: "5.5", rx: "1.2", fill: "#A5F3FC" }),
    // Layer 2: Topology bus & node linking physical NIC to virtual tunnel
    h("rect", { x: "29", y: "42.2", width: "8", height: "3", rx: "1.5", fill: "#CFFAFE" }),
    h("circle", { cx: "17.5", cy: "50.5", r: "2.5", fill: "#FFFFFF" }),
    h("rect", { x: "16.3", y: "45.5", width: "2.4", height: "4", rx: "1", fill: "#A5F3FC" }),
    // Layer 3: WireGuard encrypted tunnel shield emblem
    h("path", {
      d: "M43.5 27 53 31.2v8.6c0 6.5-4.1 11.1-9.5 13.4-5.4-2.3-9.5-6.9-9.5-13.4v-8.6L43.5 27Z",
      fill: "#CFFAFE",
    }),
    h("path", {
      d: "M43.5 27 53 31.2v8.6c0 6.5-4.1 11.1-9.5 13.4V27Z",
      fill: "#67E8F9",
    }),
    h("circle", { cx: "43.5", cy: "38.2", r: "2.6", fill: "#0E7490" }),
    h("rect", { x: "42.2", y: "39.8", width: "2.6", height: "5", rx: "1.1", fill: "#0E7490" }),
  ],
};
