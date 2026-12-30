import { defineComponent, h, useId, type Component, type VNode } from "vue";

export type HarborIconId =
  | "harbor:code-studio"
  | "harbor:dev-workbench"
  | "harbor:host-packages"
  | "harbor:local-files"
  | "harbor:harbor-info"
  | "harbor:host-monitor"
  | "harbor:host-services"
  | "harbor:host-docker"
  | "harbor:host-backup"
  | "harbor:host-disks"
  | "harbor:task-management"
  | "harbor:host-logs"
  | "harbor:host-terminal"
  | "harbor:db-studio"
  | "harbor:harbor-chat"
  | "harbor:host-firewall"
  | "harbor:host-ports"
  | "harbor:host-network"
  | "harbor:api-client"
  | "harbor:host-gateway"
  | "harbor:host-ladder"
  | "harbor:builtin-calculator"
  | "harbor:builtin-calendar"
  | "harbor:builtin-memos"
  | "harbor:builtin-package-manager"
  | "harbor:builtin-lock"
  | "harbor:secret-management"
  | "harbor:system-audit"
  | "harbor:ai-settings"
  | "harbor:ai-invocations"
  | "harbor:ai-playground"
  | "harbor:user-management"
  | "harbor:permission-management"
  | "harbor:notification-channels"
  | "harbor:object-storage"
  | "harbor:harbor-browser"
  | "harbor:notification-center"
  | "harbor:harbor-devkit";

export type HarborIconUid = (suffix: string) => string;

export interface HarborIconDefinition {
  id: HarborIconId;
  appId: string;
  label: string;
  menuKey?: string;
  palette: readonly [string, string];
  renderDefs?: (uid: HarborIconUid) => VNode[];
  renderBackground?: (uid: HarborIconUid) => VNode[];
  renderArtwork: (uid: HarborIconUid) => VNode[];
}

export function createHarborIconComponent(definition: HarborIconDefinition): Component {
  return defineComponent({
    name: `HarborIcon_${definition.appId}`,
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
      const uid: HarborIconUid = (suffix) => `${rawId}-${definition.appId}-${suffix}`;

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
            class: "harbor-app-icon",
            "data-harbor-icon": definition.id,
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
