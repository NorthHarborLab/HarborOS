/** 部分输入法在结束组合时先复位 isComposing，按键仍带有 IME 处理标识。 */
export function isCompositionKey(event: Pick<KeyboardEvent, "isComposing" | "keyCode">): boolean {
  return event.isComposing || event.keyCode === 229;
}

/** 单行输入框的回车可能触发表单隐式提交，即使控件本身没有快捷键。 */
export function preventComposingSubmit(event: KeyboardEvent): void {
  if (isCompositionKey(event) && event.target instanceof HTMLInputElement && event.target.form) {
    event.preventDefault();
  }
}

/** 跳过选词按键，普通回车只执行当前控件的操作。 */
export function handleEnter(
  event: Pick<KeyboardEvent, "key" | "isComposing" | "keyCode" | "preventDefault">,
  action: () => void,
): void {
  if (event.key !== "Enter" || isCompositionKey(event)) return;
  event.preventDefault();
  action();
}
