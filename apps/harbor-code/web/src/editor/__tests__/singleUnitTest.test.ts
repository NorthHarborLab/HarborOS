import { describe, expect, it, vi } from "vitest";
import { discoverUnitTests } from "../helpers/editorEnhancements";
import { vitestPattern } from "../helpers/runJavaScriptTest";
import {
  noTestsExecuted,
  prepareTestWorkspace,
  resolveOwningCSharpTestProject,
  vstestFilter,
} from "../helpers/singleUnitTest";

describe("single-test gutter execution", () => {
  it("saves all dirty buffers before running and rechecks the live state", async () => {
    const tabs = [{ dirty: true }, { dirty: true }];
    const save = vi.fn(async () => {
      await Promise.resolve();
      for (const tab of tabs) tab.dirty = false;
    });
    await prepareTestWorkspace(() => tabs, save);
    await prepareTestWorkspace(() => tabs, save);
    expect(save).toHaveBeenCalledOnce();
    tabs[1]!.dirty = true;
    await expect(
      prepareTestWorkspace(
        () => tabs,
        async () => {},
      ),
    ).rejects.toThrow("尚未保存");
  });

  it("blocks conflicts before and after saving", async () => {
    const tab = { dirty: true, conflict: true };
    const save = vi.fn(async () => {
      tab.conflict = true;
    });
    await expect(prepareTestWorkspace(() => [tab], save)).rejects.toThrow("冲突");
    expect(save).not.toHaveBeenCalled();
    tab.conflict = false;
    await expect(prepareTestWorkspace(() => [tab], save)).rejects.toThrow("冲突");
    expect(save).toHaveBeenCalledOnce();
  });

  it("filters exact methods and their parameter lists without matching prefixed namespaces, scopes owning .csproj, and rejects zero executed tests", () => {
    expect(vstestFilter("N.C.Method")).toBe(
      "FullyQualifiedName=N.C.Method|(FullyQualifiedName~N.C.Method\\(&FullyQualifiedName!~.N.C.Method\\()",
    );
    expect(
      resolveOwningCSharpTestProject(
        [
          { kind: "dotnet-test", relativePath: "tests/Root.Tests.csproj" },
          { kind: "dotnet-project", relativePath: "tests/sub/App.csproj" },
          { kind: "dotnet-test", relativePath: "tests/sub/Sub.Tests.csproj" },
        ],
        "tests/sub/Features/OrderTests.cs",
      ),
    ).toBe("tests/sub/Sub.Tests.csproj");
    expect(
      resolveOwningCSharpTestProject(
        [{ kind: "dotnet-test", relativePath: "tests/Sub.Tests.csproj" }],
        "other/OrderTests.cs",
      ),
    ).toBeUndefined();
    expect(noTestsExecuted({})).toBe(true);
    expect(noTestsExecuted({ total: 0 })).toBe(true);
    expect(noTestsExecuted({ total: 2, skipped: 2 })).toBe(true);
    expect(noTestsExecuted({ total: 2, skipped: 1 })).toBe(false);
  });

  it("matches the full suite and parameterized title without wildcarding literal $/% in ordinary tests", () => {
    const [test, plainTest] = discoverUnitTests(
      [
        'describe("suite (a)",()=>describe("inner",()=>it.each([[1]])("case %s + %i: $user.id", fn)))',
        'describe("billing",()=>it("formats $price and %s literally", fn))',
      ].join("\n"),
      "typescript",
    );
    expect(test?.fullyQualifiedName).toBe("suite (a) inner case %s + %i: $user.id");
    expect(test?.isParameterized).toBe(true);
    expect(plainTest?.isParameterized).toBe(false);

    const pattern = new RegExp(vitestPattern(test!.fullyQualifiedName, test!.isParameterized));
    expect(pattern.test("suite (a) inner case foo + 3: 44")).toBe(true);
    expect(pattern.test("other suite (a) inner case foo + 3: 44")).toBe(false);
    expect(pattern.test("suite (a) case foo + 3: 44")).toBe(false);
    expect(vitestPattern("%% %d %f %o %j %p %#", true)).toBe("^.* .* .* .* .* .* .*$");

    const literalPattern = new RegExp(
      vitestPattern(plainTest!.fullyQualifiedName, plainTest!.isParameterized),
    );
    expect(literalPattern.test("billing formats $price and %s literally")).toBe(true);
    expect(literalPattern.test("billing formats 19.99 and USD literally")).toBe(false);
    expect(new RegExp(vitestPattern("[one].*? (ab)")).test("[one].*? (ab) suffix")).toBe(false);
  });
});
