"use strict";
const model = document.body.dataset;
const lines = new TextDecoder().decode(Uint8Array.from(atob(model.input), c => c.charCodeAt(0))).split("\n");
const en = document.documentElement.lang === "en";
const list = document.querySelector("section");
const total = document.querySelector("output");
const check = model.kind === "checklist";
document.querySelector("h1").textContent = lines.shift();
document.querySelector("p").textContent = en ? "Local session only. Closing resets entries." : "仅本次使用，关闭后重置。";
const fields = [];
function update() {
  const sum = fields.reduce((s, f) => s + (check ? Number(f.checked) : Number(f.value)), 0);
  total.textContent = check ? sum + " / " + fields.length :
    (en ? "Sum " : "合计 ") + (Number.isFinite(sum) ? sum.toLocaleString(en ? "en" : "zh-CN", { maximumFractionDigits: 6 }) : "—");
}
for (const line of lines) {
  const label = document.createElement("label");
  const field = document.createElement("input");
  field.type = check ? "checkbox" : "number";
  field.step = "any";
  field.addEventListener("input", update);
  label.append(document.createTextNode(line), field);
  list.append(label);
  fields.push(field);
}
update();
