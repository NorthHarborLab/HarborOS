import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import type { DesktopLocalFileMount } from "@mistyberry/desktop-sdk";
import { describe, expect, it } from "vitest";
import { isMediaPreviewable, isTextPreviewable, resolveFileVisual } from "./fileIcons";
import { classifyFileKind } from "./format";
import { resolveCommandBarStatus } from "./homeScope";
import {
  clampImageZoom,
  describeMediaPlaybackError,
  formatImageResolution,
  formatMediaDuration,
  formatPreviewModalTitle,
  isPureMediaVisual,
  stepImageZoom,
} from "./mediaPreview";
import {
  buildMountMetrics,
  classifyMountSeverity,
  computeMountPercent,
  filterMounts,
  findActiveMountPath,
  summarizeMounts,
} from "./mountsView";

const SAMPLE_MOUNTS: DesktopLocalFileMount[] = [
  {
    name: "System Root",
    mountPath: "/",
    fileSystem: "ext4",
    totalBytes: 100 * 1024 ** 3,
    freeBytes: 40 * 1024 ** 3,
    usedBytes: 60 * 1024 ** 3,
  },
  {
    name: "Home Volume",
    mountPath: "/home",
    fileSystem: "xfs",
    totalBytes: 200 * 1024 ** 3,
    freeBytes: 36 * 1024 ** 3,
    usedBytes: 164 * 1024 ** 3,
  },
  {
    name: "Archive NVMe",
    mountPath: "/mnt/archive",
    fileSystem: "btrfs",
    totalBytes: 500 * 1024 ** 3,
    freeBytes: 25 * 1024 ** 3,
    usedBytes: 475 * 1024 ** 3,
  },
];

describe("local-files sidebar disentanglement & independent mounts view", () => {
  it("keeps registered libraries on top, independent scrolling Directory Tree directly below, and zero mount cards in LocalFileSidebar", () => {
    const sidebarSource = readFileSync(
      resolve(import.meta.dirname, "LocalFileSidebar.vue"),
      "utf8",
    );
    const cssSource = readFileSync(resolve(import.meta.dirname, "local-files.css"), "utf8");

    expect(sidebarSource).not.toContain("常用位置");
    expect(sidebarSource).toContain('v-if="libraries.length"');
    expect(sidebarSource).toContain('v-for="library in libraries"');
    expect(sidebarSource).not.toContain("place.path");
    expect(sidebarSource).toContain("目录树");
    expect(sidebarSource).toContain('data-testid="local-file-libraries"');
    expect(sidebarSource).toContain('data-testid="local-file-tree-section"');
    expect(sidebarSource).toContain('data-testid="local-file-tree-scroll"');
    expect(sidebarSource).toContain('data-testid="local-file-index-card"');

    // Mount cards and mounts list must be completely removed from the left sidebar
    expect(sidebarSource).not.toContain("lf-mount-card");
    expect(sidebarSource).not.toContain("磁盘与挂载");
    expect(sidebarSource).not.toContain("DesktopLocalFileMount");

    // Library section appears strictly before Directory Tree section, which appears strictly before Index Card
    const librariesIdx = sidebarSource.indexOf('data-testid="local-file-libraries"');
    const treeIdx = sidebarSource.indexOf('<div class="lf-nav-heading">目录树</div>');
    const indexCardIdx = sidebarSource.indexOf('data-testid="local-file-index-card"');
    expect(librariesIdx).toBeGreaterThan(-1);
    expect(treeIdx).toBeGreaterThan(librariesIdx);
    expect(indexCardIdx).toBeGreaterThan(treeIdx);

    // Tree scroll container owns flex: 1; min-height: 0; overflow-y: auto
    expect(cssSource).toMatch(/\.lf-tree-section\s*\{[\s\S]*?flex:\s*1;[\s\S]*?min-height:\s*0;/);
    expect(cssSource).toMatch(
      /\.lf-tree-scroll\s*\{[\s\S]*?flex:\s*1;[\s\S]*?min-height:\s*0;[\s\S]*?overflow-y:\s*auto;/,
    );
    expect(cssSource).not.toContain(".lf-mount-card");
  });

  it("wires independent LocalFileMountsView switching and click-to-navigate back to file view", () => {
    const appSource = readFileSync(resolve(import.meta.dirname, "LocalFilesApp.vue"), "utf8");
    const mountsViewSource = readFileSync(
      resolve(import.meta.dirname, "LocalFileMountsView.vue"),
      "utf8",
    );

    expect(appSource).toContain('data-testid="local-file-mounts-toggle"');
    expect(appSource).toContain("<LocalFileMountsView");
    expect(appSource).toContain('@select-mount="navigate"');
    expect(appSource).toContain('activePanel.value = "files"');

    expect(mountsViewSource).toContain('data-testid="local-file-mounts-view"');
    expect(mountsViewSource).toContain('data-testid="local-file-mount-card"');
    expect(mountsViewSource).toContain("emit('selectMount', item.mount.mountPath)");
  });

  it("computes mount usage percentages, high-load semantic severity, filtering, longest-prefix active mount, and totals", () => {
    expect(computeMountPercent(0, 100)).toBe(0);
    expect(computeMountPercent(50, 0)).toBe(0);
    expect(computeMountPercent(60, 100)).toBe(60);
    expect(classifyMountSeverity(60)).toBe("normal");
    expect(classifyMountSeverity(75)).toBe("warning");
    expect(classifyMountSeverity(89)).toBe("warning");
    expect(classifyMountSeverity(90)).toBe("danger");

    const rootMetrics = buildMountMetrics(SAMPLE_MOUNTS[0]!);
    expect(rootMetrics.usedPercent).toBe(60);
    expect(rootMetrics.severity).toBe("normal");
    expect(rootMetrics.severityLabel).toBe("正常");

    const homeMetrics = buildMountMetrics(SAMPLE_MOUNTS[1]!);
    expect(homeMetrics.usedPercent).toBe(82);
    expect(homeMetrics.severity).toBe("warning");
    expect(homeMetrics.severityLabel).toBe("高负载");

    const archiveMetrics = buildMountMetrics(SAMPLE_MOUNTS[2]!);
    expect(archiveMetrics.usedPercent).toBe(95);
    expect(archiveMetrics.severity).toBe("danger");
    expect(archiveMetrics.severityLabel).toBe("空间告急");

    expect(filterMounts(SAMPLE_MOUNTS, "xfs")).toHaveLength(1);
    expect(filterMounts(SAMPLE_MOUNTS, "/MNT/ARCHIVE")[0]?.name).toBe("Archive NVMe");
    expect(filterMounts(SAMPLE_MOUNTS, "   ")).toHaveLength(3);

    expect(findActiveMountPath(SAMPLE_MOUNTS, "/home/hope/projects")).toBe("/home");
    expect(findActiveMountPath(SAMPLE_MOUNTS, "/etc/nginx")).toBe("/");
    expect(findActiveMountPath(SAMPLE_MOUNTS, "/mnt/archive/backups/2026")).toBe("/mnt/archive");

    const summary = summarizeMounts(SAMPLE_MOUNTS);
    expect(summary.mountCount).toBe(3);
    expect(summary.totalBytes).toBe(800 * 1024 ** 3);
    expect(summary.usedBytes).toBe(699 * 1024 ** 3);
    expect(summary.freeBytes).toBe(101 * 1024 ** 3);
    expect(summary.usedPercent).toBe(87);

    expect(
      resolveCommandBarStatus({
        isMountsView: true,
        mountCount: 3,
        isSearchingIndex: false,
        searchQuery: "",
        selectedCount: 2,
        sudoMode: true,
        sudoCountdownLabel: "12:00",
        currentWritable: true,
        currentBlockedReason: null,
        homePath: "/home/hope",
      }),
    ).toEqual({
      kind: "mounts",
      label: "磁盘与挂载 · 3 个卷",
    });
  });
});

describe("local-files image, audio, and video streaming preview helpers & Fluent compliance", () => {
  it("recognizes full image, audio, and video formats including AVIF, AAC, OPUS, OGV, and SVG dual-mode", () => {
    const mediaCases: Array<[string, "image" | "audio" | "video", boolean]> = [
      ["photo.png", "image", true],
      ["photo.jpg", "image", true],
      ["photo.jpeg", "image", true],
      ["anim.gif", "image", true],
      ["banner.webp", "image", true],
      ["legacy.bmp", "image", true],
      ["favicon.ico", "image", true],
      ["hero.avif", "image", true],
      ["vector.svg", "image", false],
      ["track.mp3", "audio", true],
      ["voice.wav", "audio", true],
      ["podcast.ogg", "audio", true],
      ["master.flac", "audio", true],
      ["memo.m4a", "audio", true],
      ["stream.aac", "audio", true],
      ["call.opus", "audio", true],
      ["clip.mp4", "video", true],
      ["screen.webm", "video", true],
      ["camera.mov", "video", true],
      ["demo.ogv", "video", true],
      ["movie.mkv", "video", true],
    ];

    for (const [filename, expectedKind, expectedPureMedia] of mediaCases) {
      const visual = resolveFileVisual(filename, "file");
      const isSvg = filename.endsWith(".svg");
      expect(visual.previewKind, filename).toBe(expectedKind);
      expect(isMediaPreviewable(visual), filename).toBe(true);
      expect(isPureMediaVisual(visual, isSvg), filename).toBe(expectedPureMedia);
      expect(isTextPreviewable(visual), filename).toBe(isSvg);
      expect(classifyFileKind("file", filename.slice(filename.lastIndexOf(".")), filename)).toBe(
        expectedKind,
      );
    }
  });

  it("handles image zoom stepping, duration/resolution formatting, modal titles, and media cleanup", () => {
    expect(clampImageZoom(10)).toBe(25);
    expect(clampImageZoom(900)).toBe(400);
    expect(stepImageZoom(100, "in")).toBe(125);
    expect(stepImageZoom(100, "out")).toBe(75);

    expect(formatMediaDuration(null)).toBe("—");
    expect(formatMediaDuration(65.8)).toBe("01:05");
    expect(formatMediaDuration(3661)).toBe("1:01:01");

    expect(formatImageResolution(1920, 1080)).toBe("1920 × 1080 px");
    expect(formatImageResolution(0, 1080)).toBe("");

    expect(
      formatPreviewModalTitle({ entryName: "cover.webp", editing: false, mediaKind: "image" }),
    ).toBe("图片预览 — cover.webp");
    expect(
      formatPreviewModalTitle({ entryName: "song.flac", editing: false, mediaKind: "audio" }),
    ).toBe("音频预览 — song.flac");
    expect(
      formatPreviewModalTitle({ entryName: "demo.mp4", editing: false, mediaKind: "video" }),
    ).toBe("视频预览 — demo.mp4");

    expect(describeMediaPlaybackError("video", 4)).toContain("不支持在线解码");
    expect(describeMediaPlaybackError("audio", 2)).toContain("网络连接中断");

    const mediaComponent = readFileSync(
      resolve(import.meta.dirname, "LocalFileMediaPreview.vue"),
      "utf8",
    );
    expect(mediaComponent).toContain("el.pause()");
    expect(mediaComponent).toContain('el.removeAttribute("src")');
    expect(mediaComponent).toContain("el.load()");

    const appSource = readFileSync(resolve(import.meta.dirname, "LocalFilesApp.vue"), "utf8");
    const previewModalSource = readFileSync(
      resolve(import.meta.dirname, "LocalFilePreviewModal.vue"),
      "utf8",
    );
    expect(appSource).toContain("client.storageAdmin.localCreateMediaTicket(path, sudo)");
    expect(previewModalSource).toContain("props.createMediaTicket(target.path, useSudo)");
    expect(previewModalSource).toContain("if (isPureMedia.value) return false;");
  });

  it("enforces Windows 11 Fluent Design rules: zero hardcoded hex colors, heading <= 20px, and prefers-reduced-motion", () => {
    const filesToInspect = [
      "local-files.css",
      "LocalFileSidebar.vue",
      "LocalFileMountsView.vue",
      "LocalFileMediaPreview.vue",
      "LocalFilesApp.vue",
      "LocalFilePreviewModal.vue",
    ];

    for (const file of filesToInspect) {
      const content = readFileSync(resolve(import.meta.dirname, file), "utf8");
      // Strip `#app` ID selector before checking for hex color literals
      const sanitized = content.replace(/#app\b/g, "");
      expect(sanitized, `${file} must not contain hardcoded hex colors`).not.toMatch(
        /#[0-9a-fA-F]{3,8}\b/,
      );
    }

    const cssSource = readFileSync(resolve(import.meta.dirname, "local-files.css"), "utf8");
    expect(cssSource).toContain("prefers-reduced-motion: reduce");
    expect(cssSource).toMatch(/\.lf-mounts-heading\s*\{[\s\S]*?font-size:\s*16px;/);
  });

  it("enforces SDK 1.2.0 collapsible 52px icon rail, AppPageTransition, useAppLoading, and zero in-page banners/alerts", () => {
    const sidebarSource = readFileSync(
      resolve(import.meta.dirname, "LocalFileSidebar.vue"),
      "utf8",
    );
    const appSource = readFileSync(resolve(import.meta.dirname, "LocalFilesApp.vue"), "utf8");
    const cssSource = readFileSync(resolve(import.meta.dirname, "local-files.css"), "utf8");
    const mdBlocksSource = readFileSync(
      resolve(import.meta.dirname, "LocalFileMarkdownBlocks.vue"),
      "utf8",
    );

    // Collapsible 52px icon-only rail with >= 36x36px hit target and 3x16px --accent indicator
    expect(sidebarSource).toContain('data-testid="local-file-sidebar-rail"');
    expect(sidebarSource).toContain('data-testid="local-file-sidebar-toggle"');
    expect(cssSource).toMatch(/\.lf-sidebar\.is-collapsed\s*\{[\s\S]*?min-width:\s*52px;/);
    expect(cssSource).toMatch(
      /\.lf-rail-btn\s*\{[\s\S]*?min-width:\s*36px;[\s\S]*?min-height:\s*36px;/,
    );
    expect(cssSource).toMatch(
      /\.lf-rail-btn::before\s*\{[\s\S]*?width:\s*3px;[\s\S]*?height:\s*16px;[\s\S]*?background-color:\s*var\(--accent\);/,
    );

    // AppPageTransition, AppLoadingOverlay, useAppLoading({ delayMs: 100 }), and useAppFeedback
    expect(appSource).toContain("<AppPageTransition");
    expect(appSource).toContain("<AppLoadingOverlay");
    expect(appSource).toContain("useAppLoading({ delayMs: 100 })");
    expect(appSource).toContain("useAppFeedback(client)");

    // GFM Markdown renderer preserved while using host feedback for copy failures
    expect(mdBlocksSource).toContain('class="lf-md-alert"');
    expect(mdBlocksSource).toContain("useAppFeedback");

    // Zero handwritten FeedbackToast, window.alert, window.confirm, lf-banner, or role="alert"
    const srcRoot = resolve(import.meta.dirname, "..");
    const nonTestFiles: string[] = [];
    const walk = (dir: string): void => {
      for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const full = resolve(dir, entry.name);
        if (entry.isDirectory()) {
          walk(full);
        } else if (
          (entry.name.endsWith(".vue") ||
            entry.name.endsWith(".ts") ||
            entry.name.endsWith(".css")) &&
          !entry.name.endsWith(".test.ts")
        ) {
          nonTestFiles.push(full);
        }
      }
    };
    walk(srcRoot);

    const forbiddenUiFeedbackPattern =
      /\bFeedbackToast\b|\buseToastFeedback\b|\bwindow\.alert\b|\bwindow\.confirm\b|\blf-banner\b|role="alert"/;
    for (const filePath of nonTestFiles) {
      const content = readFileSync(filePath, "utf8");
      expect(content, `Forbidden in-page alert/toast/banner in ${filePath}`).not.toMatch(
        forbiddenUiFeedbackPattern,
      );
    }
  });
});
