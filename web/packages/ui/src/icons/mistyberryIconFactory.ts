import { defineComponent, h, useId, type Component, type VNode } from "vue";

export type MistyBerryIconId =
  | "mistyberry:code-studio"
  | "mistyberry:dev-workbench"
  | "mistyberry:host-packages"
  | "mistyberry:local-files"
  | "mistyberry:mistyberry-info"
  | "mistyberry:host-monitor"
  | "mistyberry:host-services"
  | "mistyberry:host-docker"
  | "mistyberry:host-backup"
  | "mistyberry:host-disks"
  | "mistyberry:task-management"
  | "mistyberry:host-logs"
  | "mistyberry:host-terminal"
  | "mistyberry:db-studio"
  | "mistyberry:mistyberry-chat"
  | "mistyberry:host-firewall"
  | "mistyberry:host-ports"
  | "mistyberry:host-network"
  | "mistyberry:api-client"
  | "mistyberry:host-gateway"
  | "mistyberry:host-ladder"
  | "mistyberry:builtin-calculator"
  | "mistyberry:builtin-calendar"
  | "mistyberry:builtin-memos"
  | "mistyberry:builtin-package-manager"
  | "mistyberry:builtin-lock"
  | "mistyberry:secret-management"
  | "mistyberry:system-audit"
  | "mistyberry:ai-settings"
  | "mistyberry:ai-invocations"
  | "mistyberry:ai-playground"
  | "mistyberry:user-management"
  | "mistyberry:permission-management"
  | "mistyberry:notification-channels"
  | "mistyberry:object-storage"
  | "mistyberry:mistyberry-browser"
  | "mistyberry:notification-center"
  | "mistyberry:mistyberry-devkit";

export type MistyBerryIconUid = (suffix: string) => string;

export interface MistyBerryIconDefinition {
  id: MistyBerryIconId;
  appId: string;
  label: string;
  menuKey?: string;
  palette: readonly [string, string];
  renderDefs?: (uid: MistyBerryIconUid) => VNode[];
  renderBackground?: (uid: MistyBerryIconUid) => VNode[];
  renderArtwork: (uid: MistyBerryIconUid) => VNode[];
}

export function createMistyBerryIconComponent(definition: MistyBerryIconDefinition): Component {
  return defineComponent({
    name: `MistyBerryIcon_${definition.appId}`,
    props: {
      size: {
        type: Number,
        default: 22,
      },
      frameless: {
        type: Boolean,
        default: false,
      },
    },
    setup(props) {
      const rawId = useId().replace(/[^a-zA-Z0-9_-]/g, "");
      const uid: MistyBerryIconUid = (suffix) => `${rawId}-${definition.appId}-${suffix}`;

      return () => {
        const defs = definition.renderDefs?.(uid) ?? [];
        const children: VNode[] = [];
        if (defs.length > 0) children.push(h("defs", defs));

        if (!props.frameless) {
          children.push(
            h("rect", {
              x: "0",
              y: "0",
              width: "64",
              height: "64",
              rx: "14",
              fill: definition.palette[0],
            }),
            ...(definition.renderBackground ? definition.renderBackground(uid) : []),
          );
        }

        children.push(...definition.renderArtwork(uid));

        return h(
          "svg",
          {
            class: "mistyberry-app-icon",
            "data-mistyberry-icon": definition.id,
            viewBox: "0 0 64 64",
            width: props.size,
            height: props.size,
            fill: "none",
            xmlns: "http://www.w3.org/2000/svg",
            "aria-hidden": "true",
          },
          children,
        );
      };
    },
  });
}
