// Compare adjacent luminance samples inside the detected box. Weak detail is left for review.
function sharpness(box, pixels, width, height, channels) {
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
  return count ? square / count - (sum / count) ** 2 : 0;
}

function weak({ score, box }, variance) {
  return (
    !Number.isFinite(score) ||
    score < 0.65 ||
    score > 1 ||
    Math.min(box.width, box.height) < 36 ||
    !Number.isFinite(variance) ||
    variance < 30
  );
}

export function needsReview(detection, pixels, width, height, channels) {
  return weak(detection, sharpness(detection.box, pixels, width, height, channels));
}

// Landmarks are in image coordinates. Retain only the resulting score, never the points.
function pose(points, box) {
  if (
    points?.length !== 68 ||
    points.some(({ x, y }) => !Number.isFinite(x) || !Number.isFinite(y))
  )
    return 0;
  const [left, right, nose, mouth] = [36, 45, 30, 57].map((i) => points[i]);
  const span = right.x - left.x;
  const eyesY = (left.y + right.y) / 2;
  if (
    span < box.width * 0.22 ||
    span > box.width ||
    eyesY >= nose.y ||
    nose.y >= mouth.y ||
    mouth.y - eyesY < box.height * 0.17 ||
    [left, right, nose, mouth].some(
      ({ x, y }) => x < box.x || y < box.y || x > box.x + box.width || y > box.y + box.height,
    )
  )
    return 0;
  const tilt = Math.abs(right.y - left.y) / span;
  const yaw = Math.abs((nose.x - left.x) / span - 0.5);
  if (tilt > 0.62 || yaw > 0.4) return 0;
  return 1 - (tilt + yaw) * 0.6;
}

// Both the browser and offline worker use this crop and quality policy.
export function describeFace(
  { detection, landmarks, descriptor },
  pixels,
  width,
  height,
  channels,
) {
  const { box, score } = detection;
  if (
    ![width, height, box.x, box.y, box.width, box.height].every(Number.isFinite) ||
    Math.min(width, height, box.width, box.height) <= 0 ||
    box.x >= width ||
    box.y >= height ||
    box.x + box.width <= 0 ||
    box.y + box.height <= 0 ||
    pixels.length !== width * height * channels
  )
    return [];
  const variance = sharpness(box, pixels, width, height, channels);
  const angle = pose(landmarks?.positions, box);
  const clipped =
    box.x < 0 || box.y < 0 || box.x + box.width > width || box.y + box.height > height;
  const review = clipped || !angle || weak(detection, variance);
  const size = Math.min(width, height, Math.max(box.width, box.height) * 1.75);
  const x = Math.max(0, Math.min(width - size, box.x + (box.width - size) / 2));
  const y = Math.max(0, Math.min(height - size, box.y + (box.height - size) / 2));
  const quality = review
    ? 0
    : Math.round(
        30 * score +
          25 * angle +
          25 * Math.min(1, Math.sqrt(variance / 900)) +
          20 * Math.min(1, Math.min(box.width, box.height) / 180),
      );
  return [
    {
      descriptor: Array.from(descriptor),
      review,
      quality,
      crop: [x / width, y / height, size / width, size / height],
    },
  ];
}
