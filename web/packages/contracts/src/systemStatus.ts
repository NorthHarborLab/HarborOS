export interface DesktopSystemStatus {
  project: "Harbor";
  ready: boolean;
  services: { appId: string; ready: boolean }[];
}
export interface DesktopSystemStatusApi {
  get(): Promise<DesktopSystemStatus>;
}
