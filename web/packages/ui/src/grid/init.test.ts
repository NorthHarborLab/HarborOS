import { VxeUI } from "vxe-table";
import { describe, expect, it } from "vitest";
import { initializeDesktopVxeGrid } from "./init";

describe("desktop Vxe grid initialization", () => {
  it("enables grid lines, zebra stripes and column resizing by default", () => {
    initializeDesktopVxeGrid();

    expect(VxeUI.getConfig().grid).toMatchObject({ border: true, stripe: true });
    expect(VxeUI.getConfig().table).toMatchObject({
      border: true,
      columnConfig: { resizable: true },
      showHeaderOverflow: "ellipsis",
      showOverflow: "ellipsis",
      stripe: true,
    });
  });
});
