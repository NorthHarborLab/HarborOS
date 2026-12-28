export function sceneOf(data, channels = 4) {
  let dark = 0,
    sky = 0,
    green = 0,
    warm = 0;
  for (let i = 0; i < data.length; i += channels) {
    const r = data[i],
      g = data[i + 1],
      b = data[i + 2];
    if (r + g * 2 + b < 260) dark++;
    if (b > 145 && b > r * 1.28 && b > g * 1.04 && i < data.length * 0.55) sky++;
    if (g > 75 && g > r * 1.16 && g > b * 1.18) green++;
    if (r > 160 && r > g * 1.25 && g > b * 1.12) warm++;
  }
  const n = data.length / channels;
  if (dark > n * 0.55) return "night";
  if (green > n * 0.25) return "green";
  if (sky > n * 0.18) return "sky";
  if (warm > n * 0.25) return "warm";
  return "other";
}
