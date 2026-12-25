import { desktopStorage } from "../../core/storage.svelte";

export interface Memo {
  id: string;
  title: string;
  content: string;
  completed: boolean;
  createdAt: string;
  updatedAt: string;
  reminderAt?: string | null;
  reminderDismissedAt?: string | null;
}

export interface Schedule {
  id: string;
  date: string;
  title: string;
  time?: string | null;
  notes?: string;
  createdAt: string;
  updatedAt: string;
}

export function readMemos() {
  return desktopStorage.listByPrefix<Memo>("memos", "memo:")
    .filter(({ key, value: m }) => m?.id && key === "memo:" + m.id &&
      typeof m.title === "string" && typeof m.content === "string" && typeof m.completed === "boolean" &&
      Number.isFinite(Date.parse(m.updatedAt)) && (!m.reminderAt || Number.isFinite(Date.parse(m.reminderAt))))
    .map(row => row.value)
    .sort((a, b) => Date.parse(b.updatedAt) - Date.parse(a.updatedAt));
}

export function desktopTime(zone: string) {
  const timeZone = zone === "system" ? undefined : zone;
  const formatter = new Intl.DateTimeFormat("sv-SE", {
    timeZone, year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", minute: "2-digit", hourCycle: "h23",
  });
  const local = (ms: number) => formatter.format(ms).replace(" ", "T");

  // Keep the desktop date prefix used by the clock and an unambiguous instant.
  function reminder(value: string) {
    const wall = Date.parse(value + "Z");
    if (!Number.isFinite(wall)) return null;
    let instant = wall;
    for (let i = 0; i < 3; i++) {
      const displayed = local(instant);
      if (displayed === value) {
        const offset = (wall - instant) / 60000;
        const pad = (n: number) => String(n).padStart(2, "0");
        return value + ":00" + (offset < 0 ? "-" : "+") +
          pad(Math.floor(Math.abs(offset) / 60)) + ":" + pad(Math.abs(offset) % 60);
      }
      instant += wall - Date.parse(displayed + "Z");
    }
    return null; // Nonexistent wall time during a daylight saving transition.
  }
  return { timeZone, local, reminder };
}
