export interface DesktopCommand {
  id: string;
  title: string;
  keywords?: string[];
}

export interface DesktopCommands {
  /** Replaces this module instance's registered commands. */
  register(commands: DesktopCommand[]): Promise<void>;
  unregister(ids: string[]): Promise<void>;
  open(query?: string): Promise<void>;
}

export type DesktopCommandMethod = "commands.register" | "commands.unregister" | "commands.open";
