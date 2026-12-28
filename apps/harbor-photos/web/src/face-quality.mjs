// Compare adjacent luminance samples inside the detected box. Weak detail is left for review.
export function needsReview({ score, box }, pixels, width, height, channels) {
  if (score < 0.65 || Math.min(box.width, box.height) < 36) return true;
  const left = Math.max(1, Math.floor(box.x)),
    top = Math.max(1, Math.floor(box.y));
  const right = Math.min(width - 1, Math.ceil(box.x + box.width)),
    bottom = Math.min(height - 1, Math.ceil(box.y + box.height));
  const stride = width * channels;
  const luma = (i) => (pixels[i] + pixels[i + 1] * 2 + pixels[i + 2]) / 4;
  const step = Math.max(1, Math.floor(Math.min(box.width, box.height) / 64));
  let count = 0,
    sum = 0,
    square = 0;
  for (let y = top; y < bottom; y += step) {
    for (let x = left; x < right; x += step) {
      const center = y * stride + x * channels;
      const lap =
        4 * luma(center) -
        luma(center - stride) -
        luma(center + stride) -
        luma(center - channels) -
        luma(center + channels);
      sum += lap;
      square += lap * lap;
      count++;
    }
  }
  return !count || square / count - (sum / count) ** 2 < 30;
}
