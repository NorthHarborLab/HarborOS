import { expect, it } from "vitest";
import { buffer, fixture } from "./projectFixture";
import { loadCSharpProject } from "../helpers/csharpProject";

const file = buffer("app/src/Entry.cs", "class Entry : Product {}");
const sdk = '<Project Sdk="Microsoft.NET.Sdk">';
it("orders referenced projects before the entry, honoring open buffers, settings and removals", async () => {
  const fs = fixture({
    "app/App.csproj":
      sdk +
      String.raw`<PropertyGroup><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><DefineConstants>ONE;TWO</DefineConstants></PropertyGroup><ItemGroup><ProjectReference Include="..\lib\Lib.csproj"/><Compile Remove="old/**;src/X.cs"/></ItemGroup></Project>`,
    "app/src/Entry.cs": "stale",
    "app/src/P.cs": "partial class P{}",
    "app/src/X.cs": "",
    "app/obj/Debug/Test.cs": "",
    "app/bin/M.cs": "",
    "app/old/a.cs": "",
    "app/.git/T.cs": "",
    "app/Other/Test.csproj": "",
    "app/Other/Secret.cs": "",
    "lib/Lib.csproj": sdk + "</Project>",
    "lib/商品.cs": "stale",
    "lib/No.dll": "bad",
    "other/T.cs": "",
  });
  const result = await loadCSharpProject(
    fs,
    file,
    [
      buffer("lib/商品.cs", "public class Product {}"),
      { ...buffer("app/src/P.cs", "secret"), rootPath: "/other" },
    ],
    () => true,
  );
  expect(fs.paths.sort()).toEqual(["app/App.csproj", "app/src/P.cs", "lib/Lib.csproj"]);
  expect([...result.sources.values()]).toEqual([
    file.content,
    "partial class P{}",
    "public class Product {}",
  ]);
  expect(result.projects).toHaveLength(2);
  expect(result.projects[1]).toMatchObject({
    references: [0],
    symbols: ["ONE", "TWO"],
    implicitUsings: true,
    nullable: true,
  });
  expect(result.partial).toBe(false);
});
it("blocks cycles, ignored folders, computed references, nested tasks and workspace escapes", async () => {
  const fs = fixture({
    "app/App.csproj":
      sdk +
      '<Target Name="Read"><ItemGroup><ProjectReference Include="../other/Other.csproj"/></ItemGroup></Target><ItemGroup><ProjectReference Include="../../oops.csproj"/><ProjectReference Include="../ignored/Hidden.csproj"/><ProjectReference Include="$(Root)/Other.csproj"/><ProjectReference Include="../lib/Lib.csproj"/></ItemGroup></Project>',
    "app/src/Entry.cs": "",
    "lib/Lib.csproj":
      sdk + '<ItemGroup><ProjectReference Include="../app/App.csproj"/></ItemGroup></Project>',
    "ignored/Hidden.csproj": "",
    "other/Other.csproj": "",
    "other/Other.cs": "",
  });
  const result = await loadCSharpProject(fs, file, [], () => true);
  expect(result.partial).toBe(true);
  expect(fs.paths).toEqual(["app/App.csproj", "lib/Lib.csproj"]);
  expect(result.projects.map((p) => p.references)).toEqual([[], [0]]);
});
it("keeps loose files in the current directory, limits text and stops on revoked access", async () => {
  const fs = fixture({
    "app/src/Entry.cs": "",
    "app/src/A.cs": "class A{}",
    "app/src/deeper/B.cs": "",
    "app/C.cs": "",
    "app/src/Huge.cs": "x".repeat(512 * 1024 + 1),
  });
  const result = await loadCSharpProject(fs, file, [], () => true, { fileByteLimit: 512 * 1024 });
  expect(fs.paths).toEqual(["app/src/A.cs"]);
  expect(result.limited).toBe(true);
  expect(result.partial).toBe(true);
  await expect(loadCSharpProject(fs, file, [], () => false)).rejects.toThrow("取消");
  await expect(loadCSharpProject(fs, buffer("x.csx", ""), [], () => true)).rejects.toThrow();
});
it("loads large C# projects without 240-file truncation and respects explicit limits", async () => {
  const files = Object.fromEntries(
    Array.from({ length: 260 }, (_, i) => ["app/src/" + i + ".cs", ""]),
  );
  const fullFs = fixture({ ...files, "app/App.csproj": sdk + "</Project>" });
  const full = await loadCSharpProject(fullFs, file, [], () => true);
  expect(full.limited).toBe(false);
  expect(full.sources.size).toBe(261);

  const boundedFs = fixture({ ...files, "app/App.csproj": sdk + "</Project>" });
  const bounded = await loadCSharpProject(boundedFs, file, [], () => true, { fileCountLimit: 240 });
  expect(bounded.limited).toBe(true);
  expect(bounded.sources.size).toBe(239);
  expect(boundedFs.paths.length).toBe(239);
});
