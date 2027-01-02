import { createDesktopClient, useAppFeedback } from "@mistyberry/desktop-sdk";

export const client = createDesktopClient();
export const feedback = useAppFeedback(client);
