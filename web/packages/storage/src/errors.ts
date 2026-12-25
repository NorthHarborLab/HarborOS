export class StorageError extends Error {
  constructor(
    public readonly code: "CONFLICT" | "INVALID_ARGUMENT" | "QUOTA_EXCEEDED",
    message: string,
  ) {
    super(message);
    this.name = "StorageError";
  }
}
