const controlNames: ReadonlyArray<readonly [string, string]> = [
  [".vxe-pager--home-btn", "首页"],
  [".vxe-pager--prev-btn", "上一页"],
  [".vxe-pager--next-btn", "下一页"],
  [".vxe-pager--end-btn", "末页"],
  [".vxe-pager--jump-prev", "向前跳页"],
  [".vxe-pager--jump-next", "向后跳页"],
  [".vxe-pager--goto", "页数"],
  [".vxe-pager--sizes input", "每页条数"],
  ["button.vxe-toolbar-custom-target, .vxe-toolbar-custom-target button", "列设置"],
];

/** 补齐第三方表格的图标按钮语义；观察器随所属表格一起释放。 */
export function bindGridAccessibility(root: HTMLElement): () => void {
  const synchronize = () => {
    for (const [selector, name] of controlNames) {
      for (const element of root.querySelectorAll<HTMLElement>(selector)) {
        if (element.getAttribute("aria-label") !== name) element.setAttribute("aria-label", name);
        if (element instanceof HTMLButtonElement && element.className.startsWith("vxe-pager--")) {
          element.disabled = element.classList.contains("is--disabled");
        }
      }
    }
    for (const button of root.querySelectorAll<HTMLElement>(".vxe-pager--num-btn")) {
      button.setAttribute("aria-label", `第 ${button.textContent?.trim()} 页`);
      if (button.classList.contains("is--active")) button.setAttribute("aria-current", "page");
      else button.removeAttribute("aria-current");
    }
  };
  synchronize();
  const observer = new MutationObserver(synchronize);
  observer.observe(root, {
    subtree: true,
    childList: true,
    attributes: true,
    attributeFilter: ["class"],
  });
  return () => observer.disconnect();
}
