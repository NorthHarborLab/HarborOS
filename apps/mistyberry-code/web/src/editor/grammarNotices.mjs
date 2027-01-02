import { readFileSync, readdirSync } from "node:fs";
import { gzipSync } from "node:zlib";
import { createRequire } from "node:module";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

// Vite 主包的 license 输出不包含 Worker 独立图内加载的语法包。
const resolve = createRequire(import.meta.url).resolve;
const pythonRoot = dirname(resolve("pyright/package.json"));
const typeshed = join(pythonRoot, "dist", "typeshed-fallback");
const browserRoot = dirname(resolve("@typefox/pyright-browser/package.json"));
const material = "virtual:mistyberry-material-icons";
const iconsRoot = dirname(resolve("material-icon-theme/package.json"));
function packed(value) {
  return (
    "export default " +
    JSON.stringify(gzipSync(JSON.stringify(value), { level: 9 }).toString("base64"))
  );
}
const stdlib = "virtual:mistyberry-python-stdlib";
const framework = fileURLToPath(new URL("../../roslyn-dist/csharp/", import.meta.url));
function runtimeAssets() {
  const assets = readdirSync(framework).filter((file) =>
    /^[a-z0-9._-]+\.(js|wasm|txt)$/i.test(file),
  );
  if (!assets.includes("dotnet.js") || !assets.includes("notices.txt"))
    throw Error("Roslyn 运行资源不完整");
  return assets;
}
export default {
  name: "mistyberry-editor-grammar-notices",
  resolveId(id, importer) {
    if (id === "virtual:mistyberry-code/materialAssets" && importer?.split("?")[0].endsWith("/extensions/center.ts"))
      return "\0" + material;
    if (id === "virtual:mistyberry-code/pythonStdlib" && importer?.split("?")[0].endsWith("/helpers/pyrightClient.ts"))
      return "\0" + stdlib;
  },
  load(id) {
    if (id === "\0" + material) {
      const manifest = JSON.parse(
        readFileSync(join(iconsRoot, "dist/material-icons.json"), "utf8"),
      );
      const images = {};
      for (const [name, icon] of Object.entries(manifest.iconDefinitions)) {
        images[name] = readFileSync(join(iconsRoot, "dist", icon.iconPath), "utf8");
      }
      delete manifest.iconDefinitions;
      return packed({ ...manifest, images });
    }
    if (id !== "\0" + stdlib) return;
    const files = {};
    const directory = join(typeshed, "stdlib");
    for (const entry of readdirSync(directory, { recursive: true }).sort()) {
      if (!entry.endsWith(".pyi") && entry !== "VERSIONS") continue;
      files["/typeshed-fallback/stdlib/" + entry.replaceAll("\\", "/")] = readFileSync(
        join(directory, entry),
        "utf8",
      );
    }
    return packed(files);
  },
  configureServer(server) {
    const allowed = new Set(runtimeAssets());
    server.middlewares.use("/assets/csharp", (req, res, next) => {
      const name = req.url?.slice(1);
      if (!allowed.has(name)) return next();
      res.setHeader(
        "Content-Type",
        name.endsWith(".wasm")
          ? "application/wasm"
          : name.endsWith(".js")
            ? "text/javascript"
            : "text/plain",
      );
      res.end(readFileSync(join(framework, name)));
    });
  },
  generateBundle() {
    for (const name of runtimeAssets()) {
      this.emitFile({
        type: "asset",
        fileName: "assets/csharp/" + name,
        source: readFileSync(join(framework, name)),
      });
    }

    this.emitFile({
      type: "asset",
      fileName: "assets/material-icon-theme-license.txt",
      source: readFileSync(join(iconsRoot, "LICENSE"), "utf8"),
    });
    const source = [
      "web-tree-sitter/web-tree-sitter.wasm",
      "tree-sitter-c-sharp/tree-sitter-c_sharp.wasm",
      "tree-sitter-python/tree-sitter-python.wasm",
    ]
      .map((asset) => {
        const dir = dirname(resolve(asset));
        const { name, version } = JSON.parse(readFileSync(join(dir, "package.json"), "utf8"));
        return name + " " + version + "\n\n" + readFileSync(join(dir, "LICENSE"), "utf8");
      })
      .join("\n");
    this.emitFile({ type: "asset", fileName: "assets/grammar-notices.txt", source });
    const notices = [
      [browserRoot, "LICENSE.txt"],
      [browserRoot, "dist/pyright.worker.js.LICENSE.txt"],
      [pythonRoot, "LICENSE.txt"],
      [typeshed, "LICENSE"],
    ]
      .map(([root, file]) => readFileSync(join(root, file), "utf8"))
      .join("\n");
    this.emitFile({
      type: "asset",
      fileName: "assets/python-notices.txt",
      source: "Pyright Browser / Pyright / typeshed\n" + notices,
    });
  },
};
