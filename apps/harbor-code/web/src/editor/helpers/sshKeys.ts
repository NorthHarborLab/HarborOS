import type { DesktopGenerateDevSshKeyInput } from "@mistyberry/desktop-sdk";
export interface SshKeyGenerateDraft {
  name: string;
  comment: string;
}

export interface SshKeyGenerateErrors {
  name?: string;
  comment?: string;
}

const SAFE_SSH_KEY_NAME_PATTERN = /^[A-Za-z0-9_-]{1,40}$/;

export function validateSshKeyGenerateDraft(draft: SshKeyGenerateDraft): {
  valid: boolean;
  errors: SshKeyGenerateErrors;
} {
  const errors: SshKeyGenerateErrors = {};
  const name = draft.name.trim();
  if (!name) {
    errors.name = "请输入密钥文件名称";
  } else if (name.startsWith("-") || !SAFE_SSH_KEY_NAME_PATTERN.test(name)) {
    errors.name = "密钥名称仅限 1–40 位字母、数字、下划线或连字符，且不能以 - 开头";
  }

  const comment = draft.comment.trim();
  if (comment.length > 256 || /[\0\r\n]/.test(comment)) {
    errors.comment = "公钥备注长度不能超过 256 个字符";
  }

  return {
    valid: Object.keys(errors).length === 0,
    errors,
  };
}

export function buildGenerateSshKeyPayload(
  draft: SshKeyGenerateDraft,
): DesktopGenerateDevSshKeyInput {
  const comment = draft.comment.trim();
  return {
    name: draft.name.trim(),
    comment: comment || null,
  };
}
