import { describe, expect, it } from "vitest";
import { isTextPreviewable, resolveFileVisual } from "./fileIcons";
import {
  isSafeMarkdownUrl,
  parseMarkdown,
  parseMarkdownInlines,
  sanitizeMarkdownUrl,
  type MarkdownInline,
} from "./markdownAst";
import { formatAndValidateJson, formatAndValidateXml } from "./structuredTree";
import {
  highlightCode,
  normalizeHighlightLanguage,
  TOKEN_COLOR_VARS,
  type HighlightLanguage,
} from "./syntaxHighlight";

describe("fileIcons 30+ fine-grained categories & semantic colors", () => {
  it("prioritizes exact and pattern filenames before generic extensions", () => {
    const exactCases: Array<{
      name: string;
      expectedCategory: string;
      expectedLang: HighlightLanguage;
      expectedPreview: string;
    }> = [
      {
        name: "Dockerfile",
        expectedCategory: "dockerfile",
        expectedLang: "dockerfile",
        expectedPreview: "code",
      },
      {
        name: "Containerfile.prod",
        expectedCategory: "dockerfile",
        expectedLang: "dockerfile",
        expectedPreview: "code",
      },
      {
        name: "compose.yaml",
        expectedCategory: "docker-compose",
        expectedLang: "yaml",
        expectedPreview: "code",
      },
      {
        name: "docker-compose.prod.yml",
        expectedCategory: "docker-compose",
        expectedLang: "yaml",
        expectedPreview: "code",
      },
      {
        name: "Makefile",
        expectedCategory: "build-script",
        expectedLang: "shell",
        expectedPreview: "code",
      },
      {
        name: "CMakeLists.txt",
        expectedCategory: "build-script",
        expectedLang: "shell",
        expectedPreview: "code",
      },
      {
        name: ".gitignore",
        expectedCategory: "git-config",
        expectedLang: "ini",
        expectedPreview: "code",
      },
      {
        name: ".gitattributes",
        expectedCategory: "git-config",
        expectedLang: "ini",
        expectedPreview: "code",
      },
      { name: ".env", expectedCategory: "env", expectedLang: "ini", expectedPreview: "code" },
      {
        name: ".env.production",
        expectedCategory: "env",
        expectedLang: "ini",
        expectedPreview: "code",
      },
      {
        name: "package.json",
        expectedCategory: "npm-package",
        expectedLang: "json",
        expectedPreview: "json",
      },
      {
        name: "pnpm-lock.yaml",
        expectedCategory: "lockfile",
        expectedLang: "yaml",
        expectedPreview: "code",
      },
      {
        name: "package-lock.json",
        expectedCategory: "lockfile",
        expectedLang: "json",
        expectedPreview: "json",
      },
      {
        name: "tsconfig.json",
        expectedCategory: "tsconfig",
        expectedLang: "jsonc",
        expectedPreview: "json",
      },
      {
        name: "README.md",
        expectedCategory: "readme",
        expectedLang: "markdown",
        expectedPreview: "markdown",
      },
      {
        name: "LICENSE",
        expectedCategory: "license",
        expectedLang: "plaintext",
        expectedPreview: "code",
      },
      {
        name: "nginx.conf",
        expectedCategory: "nginx-config",
        expectedLang: "ini",
        expectedPreview: "code",
      },
      {
        name: "mistyberry-host-agent.service",
        expectedCategory: "systemd-unit",
        expectedLang: "ini",
        expectedPreview: "code",
      },
      {
        name: "docker.socket",
        expectedCategory: "systemd-unit",
        expectedLang: "ini",
        expectedPreview: "code",
      },
      {
        name: "MistyBerry.Storage.csproj",
        expectedCategory: "dotnet-project",
        expectedLang: "xml",
        expectedPreview: "xml",
      },
      {
        name: "MistyBerry.slnx",
        expectedCategory: "dotnet-project",
        expectedLang: "xml",
        expectedPreview: "xml",
      },
      {
        name: "Directory.Build.props",
        expectedCategory: "dotnet-project",
        expectedLang: "xml",
        expectedPreview: "xml",
      },
      {
        name: "Directory.Build.targets",
        expectedCategory: "dotnet-project",
        expectedLang: "xml",
        expectedPreview: "xml",
      },
    ];

    for (const tc of exactCases) {
      const info = resolveFileVisual(tc.name, "file");
      expect(info.category, tc.name).toBe(tc.expectedCategory);
      expect(info.language, tc.name).toBe(tc.expectedLang);
      expect(info.previewKind, tc.name).toBe(tc.expectedPreview);
      expect(info.icon, tc.name).toBeTruthy();
      expect(info.colorVar, tc.name).not.toMatch(/#[0-9a-fA-F]{3,8}/);
    }
  });

  it("classifies 30+ distinct extension categories, special directories, and symlinks", () => {
    const extensionSamples: Array<[string, string, string, HighlightLanguage]> = [
      ["Program.cs", "csharp", "code", "csharp"],
      ["script.py", "python", "code", "python"],
      ["deploy.sh", "shell", "code", "shell"],
      ["index.ts", "typescript", "code", "typescript"],
      ["legacy.mjs", "javascript", "code", "javascript"],
      ["LocalFilesApp.vue", "vue", "code", "vue"],
      ["lib.rs", "rust", "code", "rust"],
      ["main.go", "go", "code", "go"],
      ["Service.kt", "java", "code", "java"],
      ["native.cpp", "cpp", "code", "cpp"],
      ["migration.sql", "sql", "code", "sql"],
      ["settings.json", "json", "json", "json"],
      ["module.jsonc", "jsonc", "json", "jsonc"],
      ["events.jsonl", "jsonl", "code", "json"],
      ["layout.xml", "xml", "xml", "xml"],
      ["diagram.svg", "svg", "image", "xml"],
      ["values.yaml", "yaml", "code", "yaml"],
      ["Cargo.toml", "toml", "code", "toml"],
      ["redis.conf", "config", "code", "ini"],
      ["index.html", "html", "code", "html"],
      ["theme.scss", "css", "code", "css"],
      ["guide.mdx", "markdown", "markdown", "markdown"],
      ["notes.txt", "text", "code", "plaintext"],
      ["daemon.log", "log", "code", "plaintext"],
      ["export.csv", "tabular", "code", "plaintext"],
      ["report.xlsx", "spreadsheet", "binary", "plaintext"],
      ["manual.docx", "office-doc", "binary", "plaintext"],
      ["slides.pptx", "presentation", "binary", "plaintext"],
      ["spec.pdf", "pdf", "binary", "plaintext"],
      ["tls.pem", "security-cert", "code", "plaintext"],
      ["revoked.krl", "security-cert", "binary", "plaintext"],
      ["configuration.db", "database", "binary", "plaintext"],
      ["bundle.tar.gz", "archive", "binary", "plaintext"],
      ["wallpaper.webp", "image", "image", "plaintext"],
      ["demo.mp4", "video", "video", "plaintext"],
      ["sound.flac", "audio", "audio", "plaintext"],
      ["libpam.so", "binary", "binary", "plaintext"],
    ];

    const distinctCategories = new Set<string>();
    for (const [name, expectedCat, expectedPreview, expectedLang] of extensionSamples) {
      const visual = resolveFileVisual({ name, entryKind: "file" });
      expect(visual.category, name).toBe(expectedCat);
      expect(visual.previewKind, name).toBe(expectedPreview);
      expect(visual.language, name).toBe(expectedLang);
      expect(visual.colorVar, name).not.toMatch(/#[0-9a-fA-F]{3,8}/);
      distinctCategories.add(visual.category);
    }

    // Verify SVG supports both image preview and XML source preview
    const svgVisual = resolveFileVisual("logo.svg", "file", ".svg");
    expect(svgVisual.previewKind).toBe("image");
    expect(svgVisual.language).toBe("xml");
    expect(svgVisual.supportsSourcePreview).toBe(true);
    expect(isTextPreviewable(svgVisual)).toBe(true);

    // Special directories & symlinks
    const dirNames = [
      ".git",
      "node_modules",
      "src",
      "docs",
      "tests",
      "etc",
      "home",
      "root",
      "misc",
    ];
    for (const dir of dirNames) {
      const dirVisual = resolveFileVisual(dir, "directory");
      expect(dirVisual.previewKind).toBe("binary");
      expect(isTextPreviewable(dirVisual)).toBe(false);
      distinctCategories.add(dirVisual.category);
    }

    const symVisual = resolveFileVisual("current", "symlink");
    expect(symVisual.category).toBe("symlink");
    distinctCategories.add(symVisual.category);

    expect(distinctCategories.size).toBeGreaterThanOrEqual(35);
  });
});

describe("syntaxHighlight multi-language tokenizer", () => {
  it("tokenizes C#, Python, Shell, XML, JSONC, and Vue accurately", () => {
    const csharp = highlightCode(
      `[HttpGet("content")]\npublic async Task<string> ReadAsync(int maxBytes = 2048) // comment`,
      "csharp",
    );
    expect(csharp).toHaveLength(2);
    expect(
      csharp[0]!.tokens.some((t) => t.kind === "decorator" && t.text.includes("HttpGet")),
    ).toBe(true);
    expect(csharp[1]!.tokens.some((t) => t.kind === "keyword" && t.text === "async")).toBe(true);
    expect(csharp[1]!.tokens.some((t) => t.kind === "type" && t.text === "Task")).toBe(true);
    expect(csharp[1]!.tokens.some((t) => t.kind === "number" && t.text === "2048")).toBe(true);
    expect(csharp[1]!.tokens.some((t) => t.kind === "comment")).toBe(true);

    const python = highlightCode(
      `@dataclass\ndef greet(name: str) -> str:\n    return f"hello {name}" # inline`,
      "python",
    );
    expect(python[0]!.tokens[0]).toEqual({ kind: "decorator", text: "@dataclass" });
    expect(python[1]!.tokens.some((t) => t.kind === "keyword" && t.text === "def")).toBe(true);
    expect(python[1]!.tokens.some((t) => t.kind === "type" && t.text === "str")).toBe(true);
    expect(python[2]!.tokens.some((t) => t.kind === "string")).toBe(true);

    const shell = highlightCode(
      `#!/usr/bin/env bash\nexport SOCKET_PATH="/run/mistyberry.sock"\nif [ -S "$SOCKET_PATH" ]; then echo $UID --ok; fi`,
      "shell",
    );
    expect(shell[0]!.tokens[0]!.kind).toBe("decorator");
    expect(shell[1]!.tokens.some((t) => t.kind === "keyword" && t.text === "export")).toBe(true);
    expect(shell[1]!.tokens.some((t) => t.kind === "variable" && t.text === "SOCKET_PATH")).toBe(
      true,
    );
    expect(shell[2]!.tokens.some((t) => t.kind === "variable" && t.text === "$UID")).toBe(true);
    expect(shell[2]!.tokens.some((t) => t.kind === "attr" && t.text === "--ok")).toBe(true);

    const xml = highlightCode(
      `<?xml version="1.0"?>\n<!-- header -->\n<Service enabled="true">&amp;</Service>`,
      "xml",
    );
    expect(xml[1]!.tokens[0]).toEqual({ kind: "comment", text: "<!-- header -->" });
    expect(xml[2]!.tokens.some((t) => t.kind === "tag" && t.text === "Service")).toBe(true);
    expect(xml[2]!.tokens.some((t) => t.kind === "attr" && t.text === "enabled")).toBe(true);
    expect(xml[2]!.tokens.some((t) => t.kind === "string" && t.text === '"true"')).toBe(true);
    expect(xml[2]!.tokens.some((t) => t.kind === "variable" && t.text === "&amp;")).toBe(true);

    const jsonc = highlightCode(`{\n  // port setting\n  "port": 8080,\n  "tls": true\n}`, "jsonc");
    expect(jsonc[1]!.tokens.some((t) => t.kind === "comment")).toBe(true);
    expect(jsonc[2]!.tokens.some((t) => t.kind === "property" && t.text === '"port"')).toBe(true);
    expect(jsonc[2]!.tokens.some((t) => t.kind === "number" && t.text === "8080")).toBe(true);
    expect(jsonc[3]!.tokens.some((t) => t.kind === "keyword" && t.text === "true")).toBe(true);
  });

  it("preserves exact source text across all 22 languages and caps huge minified lines cleanly", () => {
    const allLanguages: HighlightLanguage[] = [
      "csharp",
      "python",
      "shell",
      "typescript",
      "javascript",
      "vue",
      "json",
      "jsonc",
      "xml",
      "html",
      "css",
      "yaml",
      "toml",
      "ini",
      "markdown",
      "sql",
      "dockerfile",
      "rust",
      "go",
      "java",
      "cpp",
      "plaintext",
    ];

    const sampleSnippet = [
      `/* multi-line`,
      `   comment */`,
      `const key = "value"; // trailing`,
      `<div class="box">{{ count }}</div>`,
      `SELECT id, name FROM users WHERE active = true AND id = 42;`,
    ].join("\n");

    for (const lang of allLanguages) {
      const highlighted = highlightCode(sampleSnippet, lang);
      const reconstructed = highlighted
        .map((line) => line.tokens.map((t) => t.text).join(""))
        .join("\n");
      expect(reconstructed, lang).toBe(sampleSnippet);
    }

    // Verify dual-mode semantic CSS token palette has zero hardcoded hex values
    for (const cssColor of Object.values(TOKEN_COLOR_VARS)) {
      expect(cssColor).not.toMatch(/#[0-9a-fA-F]{3,8}/);
    }

    // Verify >2,000 char minified line caps quickly without losing trailing text
    const hugeMinifiedLine = `{"items":[` + `"hello",`.repeat(2000) + `"end"]}`;
    expect(hugeMinifiedLine.length).toBeGreaterThan(15000);
    const lines = highlightCode(hugeMinifiedLine, "json");
    expect(lines).toHaveLength(1);
    expect(lines[0]!.tokens.map((t) => t.text).join("")).toBe(hugeMinifiedLine);
    expect(lines[0]!.tokens[lines[0]!.tokens.length - 1]!.kind).toBe("plain");
    expect(normalizeHighlightLanguage("c#")).toBe("csharp");
    expect(normalizeHighlightLanguage("bash")).toBe("shell");
  });
});

describe("structuredTree JSON/JSONC and XML formatter, validator & tree builder", () => {
  it("formats, minifies, and builds collapsible tree nodes for JSON and JSONC", () => {
    const jsoncInput = [
      "{",
      "  // Workbench endpoint configuration",
      '  "host": "http://127.0.0.1:8080", /* keep // inside string intact */',
      '  "ports": [8080, 8443,],',
      '  "flags": { "allowSudo": true, "note": null, },',
      "}",
    ].join("\n");

    // Strict JSON mode rejects comments with exact line & column
    const strictRes = formatAndValidateJson(jsoncInput, false);
    expect(strictRes.ok).toBe(false);
    if (!strictRes.ok) {
      expect(strictRes.line).toBe(2);
      expect(strictRes.column).toBe(3);
    }

    // JSONC mode strips comments & trailing commas safely
    const jsoncRes = formatAndValidateJson(jsoncInput, true);
    expect(jsoncRes.ok).toBe(true);
    if (jsoncRes.ok) {
      expect(jsoncRes.minified).toBe(
        '{"host":"http://127.0.0.1:8080","ports":[8080,8443],"flags":{"allowSudo":true,"note":null}}',
      );
      expect(jsoncRes.formatted).toContain('\n  "host": "http://127.0.0.1:8080"');
      expect(jsoncRes.root.kind).toBe("object");
      expect(jsoncRes.root.children).toHaveLength(3);

      const hostNode = jsoncRes.root.children[0]!;
      expect(hostNode.key).toBe("host");
      expect(hostNode.kind).toBe("string");
      expect(hostNode.valueText).toBe("http://127.0.0.1:8080");

      const portsNode = jsoncRes.root.children[1]!;
      expect(portsNode.kind).toBe("array");
      expect(portsNode.children[0]!.kind).toBe("number");
      expect(portsNode.children[0]!.valueText).toBe("8080");

      const flagsNode = jsoncRes.root.children[2]!;
      expect(flagsNode.children[0]!.kind).toBe("boolean");
      expect(flagsNode.children[1]!.kind).toBe("null");
    }
  });

  it("reports accurate line and column numbers for malformed JSON", () => {
    const brokenJson = `{\n  "name": "mistyberry",\n  "broken": [1, 2\n}`;
    const res = formatAndValidateJson(brokenJson, false);
    expect(res.ok).toBe(false);
    if (!res.ok) {
      expect(res.line).toBe(4);
      expect(res.column).toBe(1);
    }
  });

  it("formats XML deterministically, builds element/attribute/comment tree, and detects line errors", () => {
    const rawXml =
      `<?xml version="1.0" encoding="utf-8"?>` +
      `<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><!-- build target --><TargetFramework>net11.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup><ItemGroup><PackageReference Include="Dapr.Client" Version="1.18.0"/></ItemGroup></Project>`;

    const res = formatAndValidateXml(rawXml);
    expect(res.ok).toBe(true);
    if (res.ok) {
      expect(res.formatted).toContain(
        '<?xml version="1.0" encoding="utf-8"?>\n<Project Sdk="Microsoft.NET.Sdk">',
      );
      expect(res.formatted).toContain(
        "  <PropertyGroup>\n    <!-- build target -->\n    <TargetFramework>net11.0</TargetFramework>",
      );
      expect(res.formatted).toContain(
        '<PackageReference Include="Dapr.Client" Version="1.18.0" />',
      );

      expect(res.root.kind).toBe("element");
      expect(res.root.key).toBe("Project");
      expect(res.root.attributes).toEqual([{ name: "Sdk", value: "Microsoft.NET.Sdk" }]);

      const propGroup = res.root.children[0]!;
      expect(propGroup.key).toBe("PropertyGroup");
      expect(propGroup.children[0]!.kind).toBe("comment");
      expect(propGroup.children[0]!.valueText).toBe("build target");
      expect(propGroup.children[1]!.key).toBe("TargetFramework");
      expect(propGroup.children[1]!.valueText).toBe("net11.0");

      // Round-trip stability
      const roundTrip = formatAndValidateXml(res.formatted);
      expect(roundTrip.ok).toBe(true);
      if (roundTrip.ok) {
        expect(roundTrip.formatted).toBe(res.formatted);
      }
    }

    // Mismatched tag on line 3
    const mismatched = `<Root>\n  <Child>\n  </Wrong>\n</Root>`;
    const errMismatch = formatAndValidateXml(mismatched);
    expect(errMismatch.ok).toBe(false);
    if (!errMismatch.ok) {
      expect(errMismatch.line).toBe(3);
      expect(errMismatch.error).toContain("Child");
      expect(errMismatch.error).toContain("Wrong");
    }

    // Unclosed tag on line 2
    const unclosed = `<Root>\n  <Unclosed attr="1">\n`;
    const errUnclosed = formatAndValidateXml(unclosed);
    expect(errUnclosed.ok).toBe(false);
    if (!errUnclosed.ok) {
      expect(errUnclosed.line).toBe(2);
    }
  });
});

describe("markdownAst zero-XSS block & inline parser", () => {
  it("parses headings, GitHub alerts, GFM tables, task lists, and syntax-highlighted code blocks", () => {
    const md = [
      "# MistyBerry 本机文件引擎",
      "",
      "> [!WARNING]",
      "> 特权操作必须通过 **MistyBerry.HostAgent** 审计执行。",
      "",
      "| 模块 | 对齐 | 状态 |",
      "| :--- | :---: | ---: |",
      "| `fileIcons.ts` | 居中 \\| 转义 | **完成** |",
      "| `a | b` | 代码管道 | ~~旧版~~ |",
      "",
      "- [x] 完成词法高亮",
      "- [ ] 接入预览弹窗",
      "  - 子列表项",
      "",
      "```csharp",
      "public sealed record HostUser(int Uid);",
      "```",
      "",
      "---",
    ].join("\n");

    const ast = parseMarkdown(md);

    expect(ast[0]).toMatchObject({
      kind: "heading",
      level: 1,
      id: "mistyberry-本机文件引擎",
    });

    expect(ast[1]).toMatchObject({
      kind: "alert",
      alertType: "warning",
      title: "警告",
    });

    const table = ast[2]!;
    expect(table.kind).toBe("table");
    if (table.kind === "table") {
      expect(table.alignments).toEqual(["left", "center", "right"]);
      expect(table.headers).toHaveLength(3);
      expect(table.rows).toHaveLength(2);
      // Verify `\|` escaped pipe stayed in cell 2 and `` `a | b` `` inline code pipe stayed in row 2 cell 1
      expect(table.rows[0]![1]![0]).toEqual({ kind: "text", text: "居中 | 转义" });
      expect(table.rows[1]![0]![0]).toEqual({ kind: "code", text: "a | b" });
      expect(table.rows[1]![2]![0]!.kind).toBe("strikethrough");
    }

    const list = ast[3]!;
    expect(list.kind).toBe("list");
    if (list.kind === "list") {
      expect(list.ordered).toBe(false);
      expect(list.items).toHaveLength(2);
      expect(list.items[0]!.checked).toBe(true);
      expect(list.items[1]!.checked).toBe(false);
      expect(list.items[1]!.blocks).toHaveLength(1);
    }

    const codeBlock = ast[4]!;
    expect(codeBlock.kind).toBe("code");
    if (codeBlock.kind === "code") {
      expect(codeBlock.language).toBe("csharp");
      expect(codeBlock.lines).toHaveLength(1);
      expect(
        codeBlock.lines[0]!.tokens.some((t) => t.kind === "keyword" && t.text === "record"),
      ).toBe(true);
    }

    expect(ast[5]).toEqual({ kind: "hr" });
  });

  it("blocks javascript:, data:, vbscript:, and obfuscated XSS URLs while allowing safe links", () => {
    expect(isSafeMarkdownUrl("https://mistyberry.local/docs")).toBe(true);
    expect(isSafeMarkdownUrl("http://192.168.1.232:8080/health")).toBe(true);
    expect(isSafeMarkdownUrl("mailto:ops@mistyberry.local")).toBe(true);
    expect(isSafeMarkdownUrl("#section-1")).toBe(true);
    expect(isSafeMarkdownUrl("./docs/ui-design-system.md")).toBe(true);

    expect(sanitizeMarkdownUrl("javascript:alert(document.cookie)")).toBeNull();
    expect(sanitizeMarkdownUrl("  JAVASCRIPT:alert(1) ")).toBeNull();
    expect(sanitizeMarkdownUrl("java\tscript:alert(1)")).toBeNull();
    expect(sanitizeMarkdownUrl("%6a%61%76%61script:alert(1)")).toBeNull();
    expect(sanitizeMarkdownUrl("data:text/html,<script>alert(1)</script>")).toBeNull();
    expect(sanitizeMarkdownUrl("vbscript:msgbox(1)")).toBeNull();
    expect(sanitizeMarkdownUrl("//evil.example.com/payload.js")).toBeNull();

    const inlines = parseMarkdownInlines(
      `[安全链接](https://example.com) 与 [危险脚本](javascript:alert(1)) 与 [Data注入](data:text/html;base64,PHNjcmlwdD4=) 及 <script>alert(1)</script>`,
    );

    const links = inlines.filter(
      (node): node is Extract<MarkdownInline, { kind: "link" }> => node.kind === "link",
    );
    expect(links).toHaveLength(1);
    expect(links[0]!.href).toBe("https://example.com");

    // Raw <script> stays a plain text token so Vue renders escaped text with 0 XSS risk
    const combinedPlainText = inlines
      .filter((n): n is Extract<MarkdownInline, { kind: "text" }> => n.kind === "text")
      .map((n) => n.text)
      .join("");
    expect(combinedPlainText).toContain("危险脚本");
    expect(combinedPlainText).toContain("Data注入");
    expect(combinedPlainText).toContain("<script>alert(1)</script>");
  });
});
