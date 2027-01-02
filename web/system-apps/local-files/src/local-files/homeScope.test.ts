import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import {
  expandHomeAlias,
  formatPasteCommandLabel,
  isWithinHome,
  OUTSIDE_HOME_FORBIDDEN_NOTICE,
  OUTSIDE_HOME_SUDO_NOTICE,
  resolveAddressBarNavigation,
  resolveCommandBarStatus,
  resolveDefaultScopedPath,
  resolveSudoExitState,
} from "./homeScope";

describe("local-files $HOME sandbox, Sudo transitions, and persistent command bar", () => {
  describe("isWithinHome", () => {
    it("accepts $HOME itself and descendants while normalizing trailing slashes", () => {
      expect(isWithinHome("/home/hope", "/home/hope")).toBe(true);
      expect(isWithinHome("/home/hope/", "/home/hope")).toBe(true);
      expect(isWithinHome("/home/hope", "/home/hope/")).toBe(true);
      expect(isWithinHome("/home/hope/projects/mistyberry/", "/home/hope/")).toBe(true);
      expect(isWithinHome("/home/hope/.mistyberry/local-file-index.db", "/home/hope")).toBe(true);
    });

    it("rejects sibling prefix collisions, parent paths, root, and .. traversal escapes", () => {
      expect(isWithinHome("/home/hopeful", "/home/hope")).toBe(false);
      expect(isWithinHome("/home/hope-admin/docs", "/home/hope")).toBe(false);
      expect(isWithinHome("/home", "/home/hope")).toBe(false);
      expect(isWithinHome("/", "/home/hope")).toBe(false);
      expect(isWithinHome("/etc/nginx/nginx.conf", "/home/hope")).toBe(false);
      expect(isWithinHome("/home/hope/../etc", "/home/hope")).toBe(false);
      expect(isWithinHome("/home/hope/docs/../../other", "/home/hope")).toBe(false);
    });

    it("returns false when home or targetPath is empty, relative, or root '/'", () => {
      expect(isWithinHome("/home/hope", "")).toBe(false);
      expect(isWithinHome("/home/hope", "   ")).toBe(false);
      expect(isWithinHome("", "/home/hope")).toBe(false);
      expect(isWithinHome("docs/readme.md", "/home/hope")).toBe(false);
      expect(isWithinHome("/etc", "/")).toBe(false);
    });
  });

  describe("expandHomeAlias & resolveDefaultScopedPath", () => {
    it("expands ~ and ~/... against homePath", () => {
      expect(expandHomeAlias("~", "/home/hope/")).toBe("/home/hope");
      expect(expandHomeAlias("~/Downloads/archive.zip", "/home/hope")).toBe(
        "/home/hope/Downloads/archive.zip",
      );
      expect(expandHomeAlias("/var/log", "/home/hope")).toBe("/var/log");
    });

    it("defaults destination/index root inside $HOME unless Sudo mode is active", () => {
      expect(resolveDefaultScopedPath("/etc/systemd", "/home/hope", false)).toBe("/home/hope");
      expect(resolveDefaultScopedPath("/home/hope/Documents", "/home/hope", false)).toBe(
        "/home/hope/Documents",
      );
      expect(resolveDefaultScopedPath("/etc/systemd", "/home/hope", true)).toBe("/etc/systemd");
    });
  });

  describe("resolveSudoExitState", () => {
    it("snaps currentPath/pathDraft back to $HOME and prunes non-home history when exiting Sudo from /etc", () => {
      const next = resolveSudoExitState({
        currentPath: "/etc/nginx",
        homePath: "/home/hope/",
        historyBack: ["/home/hope", "/home/hope/docs", "/", "/etc", "/var/log"],
        historyForward: ["/usr/local/bin", "/home/hope/Downloads"],
      });

      expect(next).toEqual({
        currentPath: "/home/hope",
        pathDraft: "/home/hope",
        snappedToHome: true,
        historyBack: ["/home/hope", "/home/hope/docs"],
        historyForward: ["/home/hope/Downloads"],
      });
    });

    it("preserves currentPath inside $HOME while still pruning system paths from history", () => {
      const next = resolveSudoExitState({
        currentPath: "/home/hope/projects",
        homePath: "/home/hope",
        historyBack: ["/", "/home/hope", "/etc"],
        historyForward: ["/root"],
      });

      expect(next).toEqual({
        currentPath: "/home/hope/projects",
        pathDraft: "/home/hope/projects",
        snappedToHome: false,
        historyBack: ["/home/hope"],
        historyForward: [],
      });
    });
  });

  describe("resolveAddressBarNavigation", () => {
    it("blocks system paths in user mode, restores pathDraft, and returns clear Sudo guidance", () => {
      const withSudoAllowed = resolveAddressBarNavigation({
        draftPath: "/etc",
        currentPath: "/home/hope/docs",
        homePath: "/home/hope",
        sudoMode: false,
        allowSudo: true,
      });
      expect(withSudoAllowed).toEqual({
        allowed: false,
        restoredDraft: "/home/hope/docs",
        message: OUTSIDE_HOME_SUDO_NOTICE,
      });

      const withoutSudoPerm = resolveAddressBarNavigation({
        draftPath: "/home/hope/../root",
        currentPath: "/home/hope",
        homePath: "/home/hope",
        sudoMode: false,
        allowSudo: false,
      });
      expect(withoutSudoPerm).toEqual({
        allowed: false,
        restoredDraft: "/home/hope",
        message: OUTSIDE_HOME_FORBIDDEN_NOTICE,
      });
    });

    it("permits ~/... inside $HOME in user mode and system paths in Sudo mode", () => {
      expect(
        resolveAddressBarNavigation({
          draftPath: "~/Downloads",
          currentPath: "/home/hope",
          homePath: "/home/hope",
          sudoMode: false,
          allowSudo: true,
        }),
      ).toEqual({
        allowed: true,
        noop: false,
        targetPath: "/home/hope/Downloads",
      });

      expect(
        resolveAddressBarNavigation({
          draftPath: "/etc/systemd",
          currentPath: "/home/hope",
          homePath: "/home/hope",
          sudoMode: true,
          allowSudo: true,
        }),
      ).toEqual({
        allowed: true,
        noop: false,
        targetPath: "/etc/systemd",
      });
    });
  });

  describe("resolveCommandBarStatus & formatPasteCommandLabel", () => {
    const baseInput = {
      isSearchingIndex: false,
      searchQuery: "",
      selectedCount: 0,
      sudoMode: false,
      sudoCountdownLabel: "14:59",
      currentWritable: true,
      currentBlockedReason: null,
      homePath: "/home/hope",
    };

    it("resolves all 5 contextual command-bar pill states in deterministic priority order", () => {
      expect(
        resolveCommandBarStatus({
          ...baseInput,
          isSearchingIndex: true,
          searchQuery: "  appsettings.json  ",
          selectedCount: 2,
          sudoMode: true,
        }),
      ).toEqual({
        kind: "index-search",
        label: "索引检索: appsettings.json",
      });

      expect(
        resolveCommandBarStatus({
          ...baseInput,
          selectedCount: 3,
          sudoMode: true,
        }),
      ).toEqual({
        kind: "selection",
        label: "已选中 3 项",
      });

      expect(
        resolveCommandBarStatus({
          ...baseInput,
          sudoMode: true,
          sudoCountdownLabel: "08:42",
        }),
      ).toEqual({
        kind: "sudo",
        label: "Sudo 全盘模式 · 08:42",
      });

      expect(
        resolveCommandBarStatus({
          ...baseInput,
          currentWritable: false,
          currentBlockedReason: "当前目录只读保护",
        }),
      ).toEqual({
        kind: "readonly",
        label: "只读目录",
        reason: "当前目录只读保护",
      });

      expect(resolveCommandBarStatus(baseInput)).toEqual({
        kind: "home",
        label: "主目录: /home/hope",
      });

      expect(resolveCommandBarStatus({ ...baseInput, homePath: "" })).toEqual({
        kind: "home",
        label: "主目录: ~",
      });
    });

    it("formats paste command button label without layout jump", () => {
      expect(formatPasteCommandLabel(null)).toBe("粘贴");
      expect(formatPasteCommandLabel(0)).toBe("粘贴");
      expect(formatPasteCommandLabel(4)).toBe("粘贴 (4)");
    });

    it("renders a permanent Win11 command bar without conditional banners above .lf-content", () => {
      const appSource = readFileSync(resolve(import.meta.dirname, "LocalFilesApp.vue"), "utf8");
      const cssSource = readFileSync(resolve(import.meta.dirname, "local-files.css"), "utf8");

      expect(appSource).toContain('class="lf-command-bar"');
      expect(appSource).toContain('data-testid="local-file-command-bar"');
      expect(appSource).not.toContain("lf-selection-bar");

      const mainMatch = appSource.match(
        /<section class="lf-main">([\s\S]*?)<div class="lf-content">/,
      );
      expect(mainMatch).not.toBeNull();
      expect(mainMatch?.[1]?.trim()).toBe("");

      expect(cssSource).toMatch(/\.lf-command-bar\s*\{[\s\S]*?height:\s*40px;/);
      expect(cssSource).toMatch(/\.lf-command-bar\s*\{[\s\S]*?min-height:\s*40px;/);
      expect(cssSource).toMatch(/\.lf-command-bar\s*\{[\s\S]*?max-height:\s*40px;/);
    });
  });
});
