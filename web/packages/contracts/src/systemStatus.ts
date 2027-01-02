export interface DesktopSystemStatus {
  project: "MistyBerry";
  ready: boolean;
  services: { appId: string; ready: boolean }[];
}
export interface DesktopSystemStatusApi {
  get(): Promise<DesktopSystemStatus>;
}
