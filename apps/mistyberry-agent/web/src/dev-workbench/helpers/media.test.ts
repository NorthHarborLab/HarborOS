import { afterEach, describe, expect, it, vi } from "vitest";
import {
  captionExcerpt,
  elapsed,
  insertExcerpt,
  mediaType,
  matchesMediaHeader,
  watchSegmentEnd,
} from "./media";

describe("desktop media excerpts", () => {
  it("recognizes only explicitly supported filename suffixes", () => {
    expect(mediaType("demo.MP4")).toBe("video/mp4");
    expect(mediaType("demo.mp4.exe")).toBeUndefined();
    expect(mediaType("mp4")).toBeUndefined();
    expect(mediaType("audio.weba")).toBe("audio/webm");
    expect(mediaType("audio.M4A")).toBe("audio/mp4");
    expect(mediaType("index.m3u8")).toBeUndefined();
  });
  it("rejects renamed playlists and mismatched local media", () => {
    const bytes = (text: string) => new TextEncoder().encode(text);
    expect(matchesMediaHeader("video/mp4", bytes("#EXTM3U\nhttps://example.invalid"))).toBe(false);
    expect(matchesMediaHeader("video/mp4", bytes("1234ftypisom"))).toBe(true);
    expect(matchesMediaHeader("audio/wav", bytes("RIFF1234WAVE"))).toBe(true);
    expect(matchesMediaHeader("audio/wav", bytes("RIFF1234WEBP"))).toBe(false);
    expect(matchesMediaHeader("audio/ogg", bytes("OggS"))).toBe(true);
    expect(matchesMediaHeader("video/webm", new Uint8Array([26, 69, 223, 163]))).toBe(true);
    expect(matchesMediaHeader("audio/mpeg", bytes("ID3"))).toBe(true);
    expect(matchesMediaHeader("audio/flac", bytes("fLaC"))).toBe(true);
  });
  it("rounds playback position to milliseconds", () => {
    expect(elapsed(59.9998)).toBe("00:01:00.000");
    expect(elapsed(7201.17)).toBe("02:00:01.170");
    expect(elapsed(Infinity)).toBe("--:--");
  });
  it("selects intersecting SRT cues and excludes touching edges", () => {
    const text =
      "1\n00:00:00,000 --> 00:00:01,500\nfirst\n\n2\n00:00:01,500 --> 00:00:02,500\nsecond\nline\n\n3\n00:00:02,100 --> 00:00:04,000\nlast\n";
    expect(captionExcerpt(text, 1.5, 2.1)).toBe("[00:00:01.500 – 00:00:02.500] second\nline");
    expect(() => captionExcerpt(text, 4, 6)).toThrow(/没有/);
  });
  it("handles WebVTT styling, comments, labels and CRLF without rendering markup", () => {
    const text =
      "\ufeffWEBVTT - test\r\n\r\nSTYLE\r\n::cue {color:red}\r\n\r\nNOTE skip\r\n00:00.150 --> 00:02.000\r\nprivate\r\n\r\nclip1\r\n00:01.000 --> 00:02.000 align:start\r\n<b>test</b>";
    expect(captionExcerpt(text, 1, 2)).toBe("[00:00:01.000 – 00:00:02.000] <b>test</b>");
  });
  it("rejects invalid timing, malformed sources and excessive output", () => {
    expect(() => captionExcerpt("bad", 0, 1)).toThrow();
    expect(() => captionExcerpt("00:01.000 --> 00:60.000\ntext", 0, 2)).toThrow();
    expect(() => captionExcerpt("00:03.000 --> 00:02.000\ntext", 0, 2)).toThrow();
    expect(() => captionExcerpt("a\0b", 0, 1)).toThrow();
    expect(() => captionExcerpt("00:00.000 --> 00:01.000\n" + "a".repeat(16000), 0, 1)).toThrow(
      /16000/,
    );
    for (const start of [-1, 1, Infinity, NaN])
      expect(() => captionExcerpt("", start, 1)).toThrow(/范围/);
  });
  it("never overwrites a prior draft or silently truncates a transcript", () => {
    expect(insertExcerpt("原稿\n", " 结果 ")).toBe("原稿\n结果");
    expect(insertExcerpt("原稿", "结果")).toBe("原稿\n结果");
    expect(() => insertExcerpt("a".repeat(63999), "b")).toThrow(/64000/);
    expect(() => insertExcerpt("原稿", " ")).toThrow();
  });
});

describe("media excerpt playback", () => {
  function playing() {
    vi.useFakeTimers();
    return Object.assign(new EventTarget(), {
      currentTime: 1,
      playbackRate: 1,
      seeking: false,
      paused: false,
      pause: vi.fn(),
    });
  }
  afterEach(() => {
    vi.useRealTimers();
  });

  it("stops between timeupdate events and restores the selected boundary", () => {
    const player = playing();
    watchSegmentEnd(player, 1.5);
    player.currentTime = 1.505;
    vi.advanceTimersByTime(500);
    expect(player.pause).toHaveBeenCalledOnce();
    expect(player.currentTime).toBe(1.5);
    expect(vi.getTimerCount()).toBe(0);
  });

  it("uses the media clock across a stall and a playback speed change", () => {
    const player = playing();
    watchSegmentEnd(player, 2);
    vi.advanceTimersByTime(1000);
    expect(player.pause).not.toHaveBeenCalled();
    player.dispatchEvent(new Event("waiting"));
    expect(vi.getTimerCount()).toBe(0);
    player.playbackRate = 2;
    player.currentTime = 1.5;
    player.dispatchEvent(new Event("playing"));
    vi.advanceTimersByTime(249);
    expect(player.pause).not.toHaveBeenCalled();
    player.currentTime = 2;
    vi.advanceTimersByTime(1);
    expect(player.pause).toHaveBeenCalledOnce();
  });

  it("detaches on pause and when a range is replaced", () => {
    const player = playing();
    watchSegmentEnd(player, 1.2)();
    watchSegmentEnd(player, 1.4);
    player.currentTime = 1.21;
    player.dispatchEvent(new Event("timeupdate"));
    player.paused = true;
    player.dispatchEvent(new Event("pause"));
    player.paused = false;
    player.currentTime = 1.5;
    player.dispatchEvent(new Event("playing"));
    vi.runAllTimers();
    expect(player.pause).not.toHaveBeenCalled();
  });
});
