import { expect, type Locator } from "@playwright/test";

export async function expectChannelLayout(dialog: Locator, labels: string[]) {
  const grid = dialog.locator(".channel-form-grid");
  await expect(grid.locator(".field-label")).toHaveText(labels);
  await expect
    .poll(() =>
      grid.evaluate((element) => {
        const fields = Array.from(element.children);
        return fields.every((field, index) => {
          const label = field.firstElementChild;
          const control = label?.nextElementSibling;
          if (!label?.matches(".field-label") || !control?.matches("input,select,.toggle-box"))
            return false;
          const box = control.getBoundingClientRect();
          if (box.height !== 34 || label.getBoundingClientRect().bottom >= box.top) return false;
          if (field.classList.contains("field-span-2"))
            return box.width === element.getBoundingClientRect().width;
          if (index % 2 === 0) return true;
          const other = fields[index - 1]!.children;
          const left = other[1]!.getBoundingClientRect();
          return (
            left.right < box.left &&
            left.top === box.top &&
            left.bottom === box.bottom &&
            other[0]!.getBoundingClientRect().top === label.getBoundingClientRect().top
          );
        });
      }),
    )
    .toBe(true);
  await expect(grid.locator(".toggle-box input").first()).toHaveCSS("width", "18px");
}
