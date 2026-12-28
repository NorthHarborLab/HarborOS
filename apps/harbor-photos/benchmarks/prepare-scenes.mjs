// Run with a verified staged CPU worker and its pinned Chinese CLIP. No photo inputs.
import { execFileSync } from "node:child_process";
import { join } from "node:path";
import { writeFileSync } from "node:fs";
const [, , stage, model] = process.argv;
if (!stage || !model) throw Error("Expected staged server directory and approved .hmodel");
const prompts = [
  ["mountain", "nature", "山景", "Mountains"],
  ["sea", "nature", "海滩", "Beach"],
  ["river", "nature", "河流", "River"],
  ["flowers", "nature", "花朵", "Flowers"],
  ["trees", "nature", "树木", "Trees"],
  ["snow", "nature", "雪景", "Snow"],
  ["sunset", "nature", "日落", "Sunset"],
  ["building", "architecture", "建筑", "Building"],
  ["street", "architecture", "街道", "Street"],
  ["bridge", "architecture", "桥梁", "Bridge"],
  ["city", "architecture", "城市夜景", "City at night"],
  ["people", "life", "人物合影", "Group photo"],
  ["sport", "life", "体育运动", "Sports"],
  ["party", "life", "聚会", "Party"],
  ["portrait", "life", "人像", "Portrait"],
  ["food", "food", "美食", "Food"],
  ["drink", "food", "饮料", "Drinks"],
  ["cake", "food", "蛋糕", "Cake"],
  ["fruit", "food", "水果", "Fruit"],
  ["cat", "animals", "猫", "Cat"],
  ["dog", "animals", "狗", "Dog"],
  ["bird", "animals", "鸟", "Bird"],
  ["horse", "animals", "马", "Horse"],
  ["insect", "animals", "昆虫", "Insect"],
  ["car", "transport", "汽车", "Car"],
  ["bike", "transport", "自行车", "Bicycle"],
  ["train", "transport", "火车", "Train"],
  ["plane", "transport", "飞机", "Airplane"],
  ["boat", "transport", "船", "Boat"],
  ["hotel", "travel", "酒店", "Hotel"],
  ["station", "travel", "车站", "Station"],
  ["landmark", "travel", "旅游景点", "Landmark"],
  ["ticket", "travel", "车票", "Travel ticket"],
  ["sign", "records", "广告招牌", "Signboard"],
  ["road", "records", "道路指示牌", "Road sign"],
  ["invoice", "records", "发票", "Invoice"],
  ["menu", "records", "菜单", "Menu"],
  ["screen", "records", "屏幕截图", "Screenshot"],
  ["doc", "records", "文档", "Document"],
  ["book", "records", "书籍", "Books"],
  ["home", "indoor", "客厅", "Living room"],
  ["office", "indoor", "办公室", "Office"],
  ["kitchen", "indoor", "厨房", "Kitchen"],
  ["restaurant", "indoor", "餐厅", "Restaurant"],
  ["poster", "art", "海报", "Poster"],
  ["comic", "art", "卡通插画", "Cartoon"],
  ["painting", "art", "绘画", "Painting"],
  ["sculpture", "art", "雕塑", "Sculpture"],
  ["unknown", "", "其他", "Other"],
  ["solid", "", "纯色背景", "Solid color"],
  ["blur", "", "模糊不清", "Blurred image"],
];
const input =
  prompts.map(([, , zh]) => JSON.stringify({ query: "一张" + zh + "的照片" })).join("\n") + "\n";
const vectors = execFileSync(process.execPath, [join(stage, "semantic.mjs"), model], {
  input,
  timeout: 120000,
  maxBuffer: 2 * 1024 * 1024,
})
  .toString()
  .trim()
  .split("\n");
if (vectors.length !== prompts.length) throw Error("Bad response");
const labels = prompts.map(([key, group, zh, en], i) => {
  const { vector } = JSON.parse(vectors[i]);
  const peak = Math.max(...vector.map(Math.abs));
  if (vector.length !== 512 || Math.abs(Math.hypot(...vector) - 1) > 0.01 || !(peak > 0))
    throw Error("Bad embedding");
  const code = Buffer.from(vector.map((x) => Math.round((x * 127) / peak))).toString("base64");
  return { key, group, zh, en, code };
});
writeFileSync(
  new URL("../server/Scenes.json", import.meta.url),
  JSON.stringify({ profile: "clip-zh-f2690486-v1", revision: 1, labels }, null, 2) + "\n",
);
