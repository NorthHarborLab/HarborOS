import { createDesktopClient, useAppFeedback } from "@harbor/desktop-sdk";

export const client = createDesktopClient();
export const feedback = useAppFeedback(client);
