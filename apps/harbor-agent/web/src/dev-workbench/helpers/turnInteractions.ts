import type { CoalescedSessionBlock } from "../definitions/types";

export interface InputQuestion {
  header: string;
  question: string;
  isSecret: boolean;
  single?: boolean;
  allowOther: boolean;
  options: { label: string; description: string }[];
}
export interface InputGroup {
  id: string;
  blocking: boolean;
  custom?: { recipient: string; step: number };
  questions: InputQuestion[];
}

function isQuestion(item: unknown): item is InputQuestion {
  if (!item || typeof item !== "object") return false;
  const question = item as Record<string, unknown>;
  return (
    typeof question.header === "string" &&
    typeof question.question === "string" &&
    typeof question.isSecret === "boolean" &&
    (question.single === undefined || typeof question.single === "boolean") &&
    typeof question.allowOther === "boolean" &&
    Array.isArray(question.options) &&
    question.options.length <= 32 &&
    question.options.every(
      (option: unknown) =>
        !!option &&
        typeof option === "object" &&
        "label" in option &&
        typeof option.label === "string" &&
        "description" in option &&
        typeof option.description === "string",
    )
  );
}

/** 根据有序事件还原本轮待答问题，不依赖发起这轮的浏览器窗口。 */
export function currentInteractions(blocks: readonly CoalescedSessionBlock[]) {
  const pending = new Map<string, InputGroup>();
  let turnId: string | undefined;
  let protectedOutput = false;
  for (const block of blocks) {
    const data = block.payload;
    if (block.kind === "user") {
      pending.clear();
      protectedOutput = false;
      turnId =
        typeof data?.turnId === "string" && /^[1-9]\d{0,18}$/u.test(data.turnId)
          ? data.turnId
          : undefined;
      continue;
    }
    if (
      block.kind !== "status" ||
      !data ||
      typeof data.inputId !== "string" ||
      !/^[a-f0-9]{32}$/u.test(data.inputId)
    )
      continue;
    if (data.type === "dev.input.closed") {
      pending.delete(data.inputId);
      if (data.sensitive === true) protectedOutput = true;
    } else if (
      (data.type === "dev.input.requested" || data.type === "dev.custom.input") &&
      Array.isArray(data.questions) &&
      data.questions.length > 0 &&
      data.questions.length <= 16 &&
      data.questions.every(isQuestion)
    ) {
      let custom: InputGroup["custom"];
      if (data.type === "dev.custom.input") {
        const q = data.questions[0];
        if (
          typeof data.recipient !== "string" ||
          !data.recipient.trim() ||
          typeof data.step !== "number" ||
          !Number.isInteger(data.step) ||
          data.step < 1 ||
          data.step > 3 ||
          data.blocking !== true ||
          data.questions.length !== 1 ||
          !q ||
          q.isSecret ||
          typeof q.single !== "boolean" ||
          (q.allowOther
            ? q.options.length !== 0 || !q.single
            : q.options.length < 2 || q.options.length > 8)
        )
          continue;
        custom = { recipient: data.recipient, step: data.step };
      }
      pending.set(data.inputId, {
        ...(custom ? { custom } : {}),
        id: data.inputId,
        blocking: data.blocking !== false,
        questions: data.questions,
      });
    }
  }
  const groups = Array.from(pending.values()).sort(
    (a, b) => Number(b.blocking) - Number(a.blocking),
  );
  return { turnId, groups, protectedOutput };
}

export function buildAnswers(group: InputGroup, selected: string[][], text: string[]) {
  const rows: string[][] = [];
  let size = 0;
  for (const [index, q] of group.questions.entries()) {
    const row = [...(selected[index] ?? [])];
    const extra = text[index] ?? "";
    if (q.allowOther && extra.trim()) row.push(extra);
    if (row.length === 0) throw new Error(`请回答第 ${index + 1} 题`);
    if (
      row.length > 32 ||
      ((q.isSecret || q.single) && row.length !== 1) ||
      new Set(row).size !== row.length
    )
      throw new Error(`请检查第 ${index + 1} 题的选项数量和重复项`);
    for (const value of row) {
      if (
        group.custom &&
        (value.length > 1000 ||
          value !== value.trim() ||
          !value ||
          (!q.allowOther && !q.options.some((option) => option.label === value)))
      )
        throw new Error("请核对选项，文字答案最多 1000 字符，首尾不要留空格");
      size += value.length;
      if (value.length > 4096 || value.includes("\0") || size > 16384)
        throw new Error("每个答案最多 4096 个字符，整组最多 16384 个字符");
    }
    rows.push(row);
  }
  return rows;
}
