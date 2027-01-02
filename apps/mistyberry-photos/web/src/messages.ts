import { createTranslator, setDesktopLocale } from "@mistyberry/desktop-sdk";

export const uiMessages = createTranslator({
  analyzedSummary: {
    "zh-CN": "已分析 {ok} 项，失败 {failed}",
    "en-US": "Analyzed {ok}, failed {failed}",
  },
  sharedWith: {
    "zh-CN": "已共享给 {name}",
    "en-US": "Shared with {name}",
  },
  visualIndexDone: {
    "zh-CN": "计算完成，无法解码 {failed}",
    "en-US": "Finished. Could not decode {failed}",
  },
  placesUpdated: {
    "zh-CN": "已更新地点 · {saved}",
    "en-US": "Places updated · {saved}",
  },
  placesPartialError: {
    "zh-CN": "部分地点不可用，请刷新并重试。已保存 {saved}",
    "en-US": "Some places are unavailable. Refresh and retry. Saved {saved}",
  },
  writebackRestored: {
    "zh-CN": "已恢复写回前的原件。当前版本另有备份。 {backup}",
    "en-US": "Original restored. The displaced version was also backed up. {backup}",
  },
  writebackSaved: {
    "zh-CN": "已写入 JPEG。原件备份位于同一文件夹。 {backup}",
    "en-US": "JPEG updated. The original backup is in the same folder. {backup}",
  },
});

export function syncPhotoLocale(locale?: string) {
  setDesktopLocale(locale);
  return locale?.toLowerCase().startsWith("en") ?? false;
}
