import { mistyberryIconPalettes } from "./appIcons";

/** Nine business-domain dual-color gradient palettes aligned with Section 6.2 of the design system. */
export const domainIconPalettes = [
  ["#60B7FF", "#0067C0"], // 0: 基础工具
  ["#4CC9C0", "#0F766E"], // 1: 组织与权限
  ["#9B9EFF", "#5B4CE0"], // 2: 账号安全
  ["#8EA4B8", "#475569"], // 3: 基础配置
  ["#5CC6FF", "#1978C8"], // 4: 消息中心
  ["#FFBE6B", "#C86D14"], // 5: 审计与运行
  ["#C084FC", "#7C3AED"], // 6: AI 服务
  ["#52D1B8", "#118A7E"], // 7: 文件存储
  ["#F28EB0", "#BE346E"], // 8: 系统监控 / 实验室
] as const;

const domainMatchers: ReadonlyArray<{ pattern: RegExp; paletteIndex: number }> = [
  {
    pattern:
      /user-round-search|clipboard-check|list-video|webhook|archive|history|workflow|list-restart|audit|task/,
    paletteIndex: 5,
  },
  { pattern: /flask|chart-no-axes|brain-circuit|\bbot\b|sparkle|\bai\b/, paletteIndex: 6 },
  {
    pattern: /hard-drive|database|server-cog|waypoint|images|clapperboard|storage|bucket|file/,
    paletteIndex: 7,
  },
  { pattern: /radio-tower|megaphone|\bsend\b|\bmail\b|\bbell\b|inbox|message/, paletteIndex: 4 },
  {
    pattern: /monitor-cog|\bbox\b|network|radio|landmark|credit-card|badge-dollar|lab/,
    paletteIndex: 8,
  },
  {
    pattern: /sliders-horizontal|book-open-text|\bhash\b|key-round|settings|\bcog\b|dict|config/,
    paletteIndex: 3,
  },
  { pattern: /activity|laptop-minimal-check|shield-ban|security|session|device/, paletteIndex: 2 },
  {
    pattern: /users|folder-tree|shield-check|badge-check|circle-user|\buser\b|role|permission/,
    paletteIndex: 1,
  },
  {
    pattern: /calculator|calendar|list-todo|package|lock-keyhole|clock|memo|lock/,
    paletteIndex: 0,
  },
];

export function appIconStyle(name: string, background?: string | null) {
  if (background && /^#[0-9a-f]{6}$/i.test(background))
    return { "--app-start": background, "--app-end": background };
  const mistyberryPalette = mistyberryIconPalettes[name as keyof typeof mistyberryIconPalettes];
  if (mistyberryPalette) return { "--app-start": mistyberryPalette[0], "--app-end": mistyberryPalette[1] };
  const normalized = name.replace(/([a-z0-9])([A-Z])/g, "$1-$2").toLowerCase();
  const matched = domainMatchers.find((entry) => entry.pattern.test(normalized));
  const index =
    matched?.paletteIndex ??
    [...name].reduce((sum, character) => sum + character.charCodeAt(0), 0) %
      domainIconPalettes.length;
  const [start, end] = domainIconPalettes[index]!;
  return { "--app-start": start, "--app-end": end };
}
