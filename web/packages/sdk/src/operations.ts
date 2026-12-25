export interface DesktopOperationContract<Input = unknown, Output = unknown> {
  readonly input?: Input;
  readonly output?: Output;
}

export type DesktopOperationDeclaration<T extends object = object> = {
  [Method in keyof T]: DesktopOperationContract<unknown, unknown>;
};

type OperationInput<T> = T extends DesktopOperationContract<infer Input, unknown> ? Input : never;
type OperationOutput<T> =
  T extends DesktopOperationContract<unknown, infer Output> ? Output : never;

export type DesktopOperationClient<T extends DesktopOperationDeclaration<T>> = {
  [Method in keyof T]: (input: OperationInput<T[Method]>) => Promise<OperationOutput<T[Method]>>;
};

export type DesktopOperationHandlers<T extends DesktopOperationDeclaration<T>> = {
  [Method in keyof T]: (
    input: OperationInput<T[Method]>,
  ) => OperationOutput<T[Method]> | Promise<OperationOutput<T[Method]>>;
};

export interface DesktopOperationBridge {
  readonly methods: readonly string[];
  dispatch(method: string, input: unknown): Promise<unknown>;
}

export function defineDesktopOperations<const T extends DesktopOperationDeclaration<T>>(
  methods: readonly (keyof T & string)[],
): {
  readonly methods: readonly (keyof T & string)[];
  readonly __contracts?: T;
} {
  if (!methods.length || new Set(methods).size !== methods.length)
    throw new Error("Desktop operation declarations must contain unique methods");
  if (methods.some((method) => !/^[a-z][A-Za-z0-9]*(?:\.[a-z][A-Za-z0-9]*)+$/.test(method)))
    throw new Error("Desktop operation names must be namespaced");
  return Object.freeze({ methods: Object.freeze([...methods]) });
}

export function createDesktopOperationClient<T extends DesktopOperationDeclaration<T>>(
  declaration: {
    readonly methods: readonly (keyof T & string)[];
    readonly __contracts?: T;
  },
  invoke: (method: string, input: unknown) => Promise<unknown>,
): DesktopOperationClient<T> {
  return Object.fromEntries(
    declaration.methods.map((method) => [method, (input: unknown) => invoke(method, input)]),
  ) as DesktopOperationClient<T>;
}

export function createDesktopOperationBridge<T extends DesktopOperationDeclaration<T>>(
  declaration: {
    readonly methods: readonly (keyof T & string)[];
    readonly __contracts?: T;
  },
  handlers: DesktopOperationHandlers<T>,
  authorize: (method: keyof T & string, input: unknown) => boolean | Promise<boolean> = () => true,
): DesktopOperationBridge {
  const allowed = new Set<string>(declaration.methods);
  return {
    methods: declaration.methods,
    async dispatch(method, input) {
      if (!allowed.has(method)) throw new Error("Desktop operation is not declared");
      const declaredMethod = method as keyof T & string;
      if (!(await authorize(declaredMethod, input)))
        throw new Error("Desktop operation is not authorized");
      const handler = handlers[declaredMethod];
      if (typeof handler !== "function") throw new Error("Desktop operation handler is missing");
      return handler(input as never);
    },
  };
}
