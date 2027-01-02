import { isDesktopChoreographyPlan, type createDesktopClient } from "@mistyberry/desktop-sdk";
import type { MindScreenCardDto, MindStreamFrameDto } from "./types";

export const tools = ["media.search", "board.workspaces.match"] as const;
export type Tool = (typeof tools)[number];
export type Phase = "idle" | "running" | "success" | "empty" | "failed" | "cancelled";
export type Channels = Record<Tool, Phase>;
export const resetChannels = (): Channels => ({ "media.search": "idle", "board.workspaces.match": "idle" });

export function updateChannel(channels: Channels, frame: MindStreamFrameDto) {
  const { tool, phase } = frame;
  if (frame.type !== "tool" || !tool || !tools.includes(tool)) return;
  if (phase === "running" || phase === "success" || phase === "empty" || phase === "failed") {
    channels[tool] = phase;
  }
}

export async function deliverCard(
  card: MindScreenCardDto,
  client: Pick<ReturnType<typeof createDesktopClient>, "desktop" | "intents">,
): Promise<void> {
  if (card.choreographyJson) {
    const plan: unknown = JSON.parse(card.choreographyJson);
    if (!isDesktopChoreographyPlan(plan)) throw new Error("invalid_plan");
    const result = await client.desktop.choreograph({ ...plan, rollbackOnFailure: true });
    if (!result.ok || result.rejectedAppIds.length) throw new Error("layout_failed");
    if (!card.targetReference) return;
  }
  if (card.targetAppId && card.targetIntent) {
    const payload = card.targetAppId === "mistyberry-board"
      ? { workspaceId: card.targetReference }
      : { reference: card.targetReference };
    await client.intents.send({ appId: card.targetAppId, intent: card.targetIntent, payload });
  }
}

// Only the POST may execute a turn. Losing the read channel must never replay it.
export async function* turnFrames(
  backend: ReturnType<typeof createDesktopClient>["appBackend"],
  payload: { text: string },
  controller: AbortController,
): AsyncGenerator<MindStreamFrameDto> {
  const { signal } = controller;
  let submitted = false;
  let submitError: unknown;
  try {
    for await (const message of backend.streamSse<MindStreamFrameDto>("/turns/events", {
      parseJson: true, signal, timeoutMs: 180000,
    })) {
      const frame = message.data;
      if (frame.type === "ready") {
        if (submitted || !frame.streamId || !/^stream_[a-f0-9]{20}$/.test(frame.streamId)) {
          throw new Error("invalid_stream");
        }
        submitted = true;
        void backend.request({
          path: "/turns/run/" + frame.streamId, method: "POST", headers: { "Content-Type": "application/json" }, body: payload, signal, timeoutMs: 180000,
        }).then((res) => {
          if (res.status !== 204) throw new Error("turn_failed");
        }).catch((err: unknown) => {
          submitError = err;
          controller.abort(err);
        });
      } else if (submitted) {
        yield frame;
      }
    }
  } catch (err) {
    throw submitError ?? err;
  }
}
