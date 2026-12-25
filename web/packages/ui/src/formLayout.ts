/** 在共享表单中根据内容分配字段空间，输入过程中保持列位置稳定。 */
export function bindFormLayout(body: HTMLElement) {
  const fieldSelector = ".desktop-form-grid > *";
  let frame: number | undefined;
  let previousWidth = 0;
  const initialized = new WeakSet<HTMLElement>();

  function contentWidth(value: string): number {
    return Array.from(value).reduce(
      (width, char) => width + ((char.codePointAt(0) ?? 0) > 255 ? 2 : 1),
      0,
    );
  }

  function sizeField(field: HTMLElement, force = false): void {
    if (!force && initialized.has(field) && field.contains(document.activeElement)) return;
    initialized.add(field);
    const controls = field.querySelectorAll("input, select, textarea");
    if (controls.length !== 1) return;
    const control = controls[0];
    let value = "";
    if (control instanceof HTMLInputElement) {
      if (!["text", "search", "email", "url", "tel"].includes(control.type)) return;
      value = control.value;
    } else if (control instanceof HTMLSelectElement && !control.multiple) {
      value = control.selectedOptions[0]?.textContent ?? "";
    } else return;
    const length = contentWidth(value);
    if (length > 80) field.dataset.formContentSpan = "full";
    else if (length > 36) field.dataset.formContentSpan = "wide";
    else delete field.dataset.formContentSpan;
  }

  function sizeTextarea(textarea: HTMLTextAreaElement): void {
    if (!textarea.getClientRects().length || textarea.dataset.formAutosize === "false") return;
    const style = getComputedStyle(textarea);
    const lineHeight = parseFloat(style.lineHeight) || parseFloat(style.fontSize) * 1.5;
    const padding = parseFloat(style.paddingTop) + parseFloat(style.paddingBottom);
    const borders = parseFloat(style.borderTopWidth) + parseFloat(style.borderBottomWidth);
    const minimum = Math.max(
      parseFloat(style.minHeight) || 0,
      Math.min(textarea.rows, 4) * lineHeight + padding + borders,
    );
    const maximum = Math.max(
      minimum,
      Math.min(320, body.ownerDocument.defaultView!.innerHeight / 2),
    );
    textarea.style.height = "auto";
    textarea.style.height = `${Math.min(maximum, Math.max(minimum, textarea.scrollHeight + borders))}px`;
    textarea.style.overflowY = textarea.scrollHeight + borders > maximum ? "auto" : "hidden";
  }

  function refresh(): void {
    const scrollTop = body.scrollTop;
    body.querySelectorAll<HTMLElement>(fieldSelector).forEach((field) => sizeField(field));
    body.querySelectorAll<HTMLTextAreaElement>(".desktop-form-grid textarea").forEach(sizeTextarea);
    body.scrollTop = scrollTop;
  }

  function schedule(): void {
    if (frame !== undefined) return;
    frame = requestAnimationFrame(() => {
      frame = undefined;
      refresh();
    });
  }

  function onInput(event: Event): void {
    if (event.target instanceof HTMLTextAreaElement && event.target.closest(".desktop-form-grid"))
      sizeTextarea(event.target);
  }

  function onFocusOut(event: FocusEvent): void {
    if (!(event.target instanceof HTMLElement)) return;
    const field = event.target.closest<HTMLElement>(fieldSelector);
    if (field) sizeField(field, true);
  }

  const resize = new ResizeObserver(([entry]) => {
    if (!entry || Math.abs(entry.contentRect.width - previousWidth) < 1) return;
    previousWidth = entry.contentRect.width;
    schedule();
  });
  const mutation = new MutationObserver(schedule);
  resize.observe(body);
  mutation.observe(body, { childList: true, subtree: true });
  body.addEventListener("input", onInput);
  body.addEventListener("focusout", onFocusOut);
  schedule();

  return {
    refresh: schedule,
    dispose(): void {
      resize.disconnect();
      mutation.disconnect();
      if (frame !== undefined) cancelAnimationFrame(frame);
      body.removeEventListener("input", onInput);
      body.removeEventListener("focusout", onFocusOut);
    },
  };
}
