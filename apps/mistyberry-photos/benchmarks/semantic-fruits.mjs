// Local Fruits-360 Test subset from Mihai Oltean, CC BY-SA 4.0.
// https://github.com/fruits-360/fruits-360-100x100/blob/main/LICENSE
// The fixed Chinese class terms are a classification proxy, not user search logs.
import { readdirSync } from "node:fs";
import { join } from "node:path";
const classes = [
  ["Almonds", "杏仁"],
  ["Apple Red", "红苹果"],
  ["Apricot", "杏子"],
  ["Avocado", "牛油果"],
  ["Banana", "香蕉"],
  ["Beetroot", "甜菜根"],
  ["Blackberry", "黑莓"],
  ["Blueberry", "蓝莓"],
  ["Cabbage red", "紫甘蓝"],
  ["Cactus fruit", "仙人掌果"],
  ["Cantaloupe", "哈密瓜"],
  ["Carambola", "杨桃"],
  ["Carrot", "胡萝卜"],
  ["Cauliflower", "花椰菜"],
  ["Celery", "芹菜"],
  ["Cherry", "樱桃"],
  ["Chestnut", "栗子"],
  ["Cocos", "椰子"],
  ["Corn", "玉米"],
  ["Cucumber", "黄瓜"],
  ["Dates", "椰枣"],
  ["Eggplant", "茄子"],
  ["Fig", "无花果"],
  ["Ginger", "生姜"],
  ["Grape Blue", "紫葡萄"],
  ["Grapefruit Pink", "葡萄柚"],
  ["Guava", "番石榴"],
  ["Hazelnut", "榛子"],
  ["Kaki", "柿子"],
  ["Kiwi", "猕猴桃"],
  ["Lemon", "柠檬"],
  ["Lychee", "荔枝"],
  ["Mango", "芒果"],
  ["Mushroom champignon", "白蘑菇"],
  ["Onion Red", "红洋葱"],
  ["Orange", "橙子"],
  ["Papaya", "木瓜"],
  ["Peach", "桃子"],
  ["Pear", "梨子"],
  ["Pepper Green", "青椒"],
  ["Pineapple", "菠萝"],
  ["Pistachio", "开心果"],
  ["Pitahaya Red", "火龙果"],
  ["Pomegranate", "石榴"],
  ["Potato White", "土豆"],
  ["Strawberry", "草莓"],
  ["Tomato", "番茄"],
  ["Walnut", "核桃"],
  ["Watermelon", "西瓜"],
  ["garlic bulb", "大蒜"],
];
const root = process.argv[2];
if (!root) throw Error("Pass a local Fruits-360 Test folder");
const images = [],
  queries = [];
for (const [name, text] of classes) {
  const folder = name + " 1";
  const pool = readdirSync(join(root, folder))
    .filter((x) => x.endsWith(".jpg"))
    .sort();
  if (pool.length < 10) throw Error("Missing test samples");
  const relevant = [];
  for (let j = 0; j < 10; j++) {
    const id = String(images.length).padStart(3, "0");
    const file = folder + "/" + pool[Math.floor((j * pool.length) / 10)];
    images.push({ id, file });
    relevant.push(id);
  }
  queries.push({ text, relevant });
}
console.log(JSON.stringify({ version: 1, images, queries }, null, 2));
