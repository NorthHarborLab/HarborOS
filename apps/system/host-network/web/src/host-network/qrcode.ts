/**
 * Pure TypeScript zero-dependency ISO/IEC 18004 QR Code matrix encoder & inline SVG generator.
 * Designed for offline intranet & non-secure HTTP (`!window.isSecureContext`) WireGuard client scanning.
 */

export type QrErrorCorrectionLevel = "L" | "M" | "Q" | "H";

export interface QrMatrixResult {
  readonly version: number;
  readonly size: number;
  readonly errorCorrectionLevel: QrErrorCorrectionLevel;
  readonly mask: number;
  readonly modules: ReadonlyArray<ReadonlyArray<boolean>>;
}

export interface QrSvgRenderResult extends QrMatrixResult {
  readonly margin: number;
  readonly viewBoxSize: number;
  readonly pathData: string;
  readonly svgMarkup: string;
}

const FORMAT_EC_BITS: Record<QrErrorCorrectionLevel, number> = {
  L: 1,
  M: 0,
  Q: 3,
  H: 2,
};

const ECC_CODEWORDS_PER_BLOCK: Record<QrErrorCorrectionLevel, readonly number[]> = {
  L: [
    -1, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30,
    30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30,
  ],
  M: [
    -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28,
    28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
  ],
  Q: [
    -1, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30,
    30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30,
  ],
  H: [
    -1, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30,
    30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30,
  ],
};

const NUM_ERROR_CORRECTION_BLOCKS: Record<QrErrorCorrectionLevel, readonly number[]> = {
  L: [
    -1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14,
    15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25,
  ],
  M: [
    -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23,
    25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49,
  ],
  Q: [
    -1, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34,
    34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68,
  ],
  H: [
    -1, 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35,
    37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81,
  ],
};

function gfMultiply(x: number, y: number): number {
  let z = 0;
  for (let i = 7; i >= 0; i -= 1) {
    z = (z << 1) ^ ((z >>> 7) * 0x11d);
    z ^= ((y >>> i) & 1) * x;
  }
  return z;
}

function reedSolomonComputeDivisor(degree: number): Uint8Array {
  const result = new Uint8Array(degree);
  result[degree - 1] = 1;
  let root = 1;
  for (let i = 0; i < degree; i += 1) {
    for (let j = 0; j < degree; j += 1) {
      result[j] = gfMultiply(result[j]!, root);
      if (j + 1 < degree) {
        result[j] = result[j]! ^ result[j + 1]!;
      }
    }
    root = gfMultiply(root, 0x02);
  }
  return result;
}

function reedSolomonComputeRemainder(data: Uint8Array, divisor: Uint8Array): Uint8Array {
  const result = new Uint8Array(divisor.length);
  for (const byte of data) {
    const factor = byte ^ result[0]!;
    result.copyWithin(0, 1);
    result[divisor.length - 1] = 0;
    for (let i = 0; i < divisor.length; i += 1) {
      result[i]! ^= gfMultiply(divisor[i]!, factor);
    }
  }
  return result;
}

function getAlignmentPatternPositions(version: number): number[] {
  if (version === 1) return [];
  const numAlign = Math.floor(version / 7) + 2;
  const step =
    version === 32 ? 26 : Math.floor((version * 4 + numAlign * 2 + 1) / (numAlign * 2 - 2)) * 2;
  const result: number[] = [6];
  for (let pos = version * 4 + 10; result.length < numAlign; pos -= step) {
    result.splice(1, 0, pos);
  }
  return result;
}

function getNumRawDataModules(version: number): number {
  let result = (16 * version + 128) * version + 64;
  if (version >= 2) {
    const numAlign = Math.floor(version / 7) + 2;
    result -= (25 * numAlign - 10) * numAlign - 55;
    if (version >= 7) {
      result -= 36;
    }
  }
  return result;
}

function getNumDataCodewords(version: number, ecl: QrErrorCorrectionLevel): number {
  return (
    Math.floor(getNumRawDataModules(version) / 8) -
    ECC_CODEWORDS_PER_BLOCK[ecl][version]! * NUM_ERROR_CORRECTION_BLOCKS[ecl][version]!
  );
}

function getBit(value: number, bitIndex: number): boolean {
  return ((value >>> bitIndex) & 1) !== 0;
}

function appendBits(val: number, len: number, bitBuffer: number[]): void {
  for (let i = len - 1; i >= 0; i -= 1) {
    bitBuffer.push((val >>> i) & 1);
  }
}

interface FunctionGrid {
  readonly size: number;
  readonly modules: boolean[][];
  readonly isFunction: boolean[][];
}

function createFunctionGrid(version: number): FunctionGrid {
  const size = version * 4 + 17;
  const modules: boolean[][] = Array.from({ length: size }, () => Array<boolean>(size).fill(false));
  const isFunction: boolean[][] = Array.from({ length: size }, () =>
    Array<boolean>(size).fill(false),
  );

  const setFunctionModule = (x: number, y: number, isDark: boolean) => {
    modules[y]![x] = isDark;
    isFunction[y]![x] = true;
  };

  // Timing patterns
  for (let i = 0; i < size; i += 1) {
    setFunctionModule(6, i, i % 2 === 0);
    setFunctionModule(i, 6, i % 2 === 0);
  }

  // 3 Finder patterns + white separators
  const drawFinderPattern = (cx: number, cy: number) => {
    for (let dy = -4; dy <= 4; dy += 1) {
      for (let dx = -4; dx <= 4; dx += 1) {
        const xx = cx + dx;
        const yy = cy + dy;
        if (xx >= 0 && xx < size && yy >= 0 && yy < size) {
          const dist = Math.max(Math.abs(dx), Math.abs(dy));
          setFunctionModule(xx, yy, dist !== 2 && dist !== 4);
        }
      }
    }
  };
  drawFinderPattern(3, 3);
  drawFinderPattern(size - 4, 3);
  drawFinderPattern(3, size - 4);

  // Alignment patterns
  const alignPos = getAlignmentPatternPositions(version);
  const numAlign = alignPos.length;
  for (let i = 0; i < numAlign; i += 1) {
    for (let j = 0; j < numAlign; j += 1) {
      const isFinderCorner =
        (i === 0 && j === 0) || (i === 0 && j === numAlign - 1) || (i === numAlign - 1 && j === 0);
      if (!isFinderCorner) {
        const cx = alignPos[i]!;
        const cy = alignPos[j]!;
        for (let dy = -2; dy <= 2; dy += 1) {
          for (let dx = -2; dx <= 2; dx += 1) {
            setFunctionModule(cx + dx, cy + dy, Math.max(Math.abs(dx), Math.abs(dy)) !== 1);
          }
        }
      }
    }
  }

  // Reserve format bit slots & fixed dark module
  for (let i = 0; i <= 5; i += 1) setFunctionModule(8, i, false);
  setFunctionModule(8, 7, false);
  setFunctionModule(8, 8, false);
  setFunctionModule(7, 8, false);
  for (let i = 9; i < 15; i += 1) setFunctionModule(14 - i, 8, false);
  for (let i = 0; i < 8; i += 1) setFunctionModule(size - 1 - i, 8, false);
  for (let i = 8; i < 15; i += 1) setFunctionModule(8, size - 15 + i, false);
  setFunctionModule(8, size - 8, true);

  // Version info blocks (v >= 7)
  if (version >= 7) {
    let rem = version;
    for (let i = 0; i < 12; i += 1) {
      rem = (rem << 1) ^ ((rem >>> 11) * 0x1f25);
    }
    const bits = (version << 12) | rem;
    for (let i = 0; i < 18; i += 1) {
      const color = getBit(bits, i);
      const a = size - 11 + (i % 3);
      const b = Math.floor(i / 3);
      setFunctionModule(a, b, color);
      setFunctionModule(b, a, color);
    }
  }

  return { size, modules, isFunction };
}

function drawFormatBits(
  modules: boolean[][],
  size: number,
  ecl: QrErrorCorrectionLevel,
  mask: number,
): void {
  const data = (FORMAT_EC_BITS[ecl] << 3) | mask;
  let rem = data;
  for (let i = 0; i < 10; i += 1) {
    rem = (rem << 1) ^ ((rem >>> 9) * 0x537);
  }
  const bits = ((data << 10) | rem) ^ 0x5412;

  for (let i = 0; i <= 5; i += 1) modules[i]![8] = getBit(bits, i);
  modules[7]![8] = getBit(bits, 6);
  modules[8]![8] = getBit(bits, 7);
  modules[8]![7] = getBit(bits, 8);
  for (let i = 9; i < 15; i += 1) modules[8]![14 - i] = getBit(bits, i);

  for (let i = 0; i < 8; i += 1) modules[8]![size - 1 - i] = getBit(bits, i);
  for (let i = 8; i < 15; i += 1) modules[size - 15 + i]![8] = getBit(bits, i);
  modules[size - 8]![8] = true;
}

function addEccAndInterleave(
  data: Uint8Array,
  version: number,
  ecl: QrErrorCorrectionLevel,
): Uint8Array {
  const numBlocks = NUM_ERROR_CORRECTION_BLOCKS[ecl][version]!;
  const blockEccLen = ECC_CODEWORDS_PER_BLOCK[ecl][version]!;
  const rawCodewords = Math.floor(getNumRawDataModules(version) / 8);
  const numShortBlocks = numBlocks - (rawCodewords % numBlocks);
  const shortBlockLen = Math.floor(rawCodewords / numBlocks);

  const blocks: Uint8Array[] = [];
  const rsDiv = reedSolomonComputeDivisor(blockEccLen);
  let k = 0;
  for (let i = 0; i < numBlocks; i += 1) {
    const datLen = shortBlockLen - blockEccLen + (i < numShortBlocks ? 0 : 1);
    const dat = data.subarray(k, k + datLen);
    k += datLen;
    const ecc = reedSolomonComputeRemainder(dat, rsDiv);
    const block = new Uint8Array(shortBlockLen + 1);
    block.set(dat, 0);
    // Place ECC starting at shortBlockLen - blockEccLen + (long ? 1 : 0), Wait:
    // Keep data and ecc separate for cleaner interleaving!
    const combined = new Uint8Array(datLen + blockEccLen);
    combined.set(dat, 0);
    combined.set(ecc, datLen);
    blocks.push(combined);
  }

  const result = new Uint8Array(rawCodewords);
  let outIdx = 0;
  const maxDataLen = shortBlockLen - blockEccLen + 1;
  for (let col = 0; col < maxDataLen; col += 1) {
    for (let b = 0; b < numBlocks; b += 1) {
      const datLen = shortBlockLen - blockEccLen + (b < numShortBlocks ? 0 : 1);
      if (col < datLen) {
        result[outIdx] = blocks[b]![col]!;
        outIdx += 1;
      }
    }
  }
  for (let col = 0; col < blockEccLen; col += 1) {
    for (let b = 0; b < numBlocks; b += 1) {
      const datLen = shortBlockLen - blockEccLen + (b < numShortBlocks ? 0 : 1);
      result[outIdx] = blocks[b]![datLen + col]!;
      outIdx += 1;
    }
  }
  return result;
}

function drawCodewords(
  modules: boolean[][],
  isFunction: boolean[][],
  size: number,
  data: Uint8Array,
): void {
  let bitIdx = 0;
  const totalBits = data.length * 8;
  for (let right = size - 1; right >= 1; right -= 2) {
    if (right === 6) right = 5;
    for (let vert = 0; vert < size; vert += 1) {
      for (let j = 0; j < 2; j += 1) {
        const x = right - j;
        const upward = ((right + 1) & 2) === 0;
        const y = upward ? size - 1 - vert : vert;
        if (!isFunction[y]![x] && bitIdx < totalBits) {
          modules[y]![x] = getBit(data[bitIdx >>> 3]!, 7 - (bitIdx & 7));
          bitIdx += 1;
        }
      }
    }
  }
}

function maskBit(mask: number, x: number, y: number): boolean {
  switch (mask) {
    case 0:
      return (x + y) % 2 === 0;
    case 1:
      return y % 2 === 0;
    case 2:
      return x % 3 === 0;
    case 3:
      return (x + y) % 3 === 0;
    case 4:
      return (Math.floor(x / 3) + Math.floor(y / 2)) % 2 === 0;
    case 5:
      return ((x * y) % 2) + ((x * y) % 3) === 0;
    case 6:
      return (((x * y) % 2) + ((x * y) % 3)) % 2 === 0;
    case 7:
      return (((x + y) % 2) + ((x * y) % 3)) % 2 === 0;
    default:
      return false;
  }
}

function applyMask(
  modules: boolean[][],
  isFunction: boolean[][],
  size: number,
  mask: number,
): void {
  for (let y = 0; y < size; y += 1) {
    for (let x = 0; x < size; x += 1) {
      if (!isFunction[y]![x] && maskBit(mask, x, y)) {
        modules[y]![x] = !modules[y]![x];
      }
    }
  }
}

function finderPenaltyCountPatterns(runHistory: readonly number[], size: number): number {
  const n = runHistory[1]!;
  const core =
    n > 0 &&
    runHistory[2] === n &&
    runHistory[3] === n * 3 &&
    runHistory[4] === n &&
    runHistory[5] === n;
  return (
    ((core && runHistory[0]! >= n * 4 && runHistory[6]! >= n ? 1 : 0) +
      (core && runHistory[6]! >= n * 4 && runHistory[0]! >= n ? 1 : 0)) *
    (size >= 0 ? 1 : 1)
  );
}

function finderPenaltyTerminateAndCount(
  currentRunColor: boolean,
  currentRunLength: number,
  runHistory: number[],
  size: number,
): number {
  let len = currentRunLength;
  if (currentRunColor) {
    finderPenaltyAddHistory(len, runHistory, size);
    len = 0;
  }
  len += size;
  finderPenaltyAddHistory(len, runHistory, size);
  return finderPenaltyCountPatterns(runHistory, size);
}

function finderPenaltyAddHistory(
  currentRunLength: number,
  runHistory: number[],
  size: number,
): void {
  const adjusted = runHistory[0] === 0 ? currentRunLength + size : currentRunLength;
  runHistory.pop();
  runHistory.unshift(adjusted);
}

function computePenaltyScore(modules: ReadonlyArray<ReadonlyArray<boolean>>, size: number): number {
  let result = 0;

  // N1 + N3 horizontal
  for (let y = 0; y < size; y += 1) {
    let runColor = false;
    let runX = 0;
    const runHistory = [0, 0, 0, 0, 0, 0, 0];
    for (let x = 0; x < size; x += 1) {
      if (modules[y]![x] === runColor) {
        runX += 1;
        if (runX === 5) result += 3;
        else if (runX > 5) result += 1;
      } else {
        finderPenaltyAddHistory(runX, runHistory, size);
        if (!runColor) {
          result += finderPenaltyCountPatterns(runHistory, size) * 40;
        }
        runColor = Boolean(modules[y]![x]);
        runX = 1;
      }
    }
    result += finderPenaltyTerminateAndCount(runColor, runX, runHistory, size) * 40;
  }

  // N1 + N3 vertical
  for (let x = 0; x < size; x += 1) {
    let runColor = false;
    let runY = 0;
    const runHistory = [0, 0, 0, 0, 0, 0, 0];
    for (let y = 0; y < size; y += 1) {
      if (modules[y]![x] === runColor) {
        runY += 1;
        if (runY === 5) result += 3;
        else if (runY > 5) result += 1;
      } else {
        finderPenaltyAddHistory(runY, runHistory, size);
        if (!runColor) {
          result += finderPenaltyCountPatterns(runHistory, size) * 40;
        }
        runColor = Boolean(modules[y]![x]);
        runY = 1;
      }
    }
    result += finderPenaltyTerminateAndCount(runColor, runY, runHistory, size) * 40;
  }

  // N2: 2x2 blocks of identical color
  for (let y = 0; y < size - 1; y += 1) {
    for (let x = 0; x < size - 1; x += 1) {
      const c = modules[y]![x];
      if (c === modules[y]![x + 1] && c === modules[y + 1]![x] && c === modules[y + 1]![x + 1]) {
        result += 3;
      }
    }
  }

  // N4: balance of dark and light modules
  let dark = 0;
  for (const row of modules) {
    for (const cell of row) {
      if (cell) dark += 1;
    }
  }
  const total = size * size;
  const k = Math.ceil(Math.abs(dark * 20 - total * 10) / total) - 1;
  result += Math.max(0, k) * 10;
  return result;
}

function charCountBitsForByteMode(version: number): number {
  return version <= 9 ? 8 : 16;
}

/**
 * Encodes UTF-8 text into a verified ISO/IEC 18004 QR Code boolean module matrix.
 */
export function encodeQrMatrix(
  text: string,
  preferredEcl: QrErrorCorrectionLevel = "M",
): QrMatrixResult {
  const utf8Bytes = new TextEncoder().encode(text);
  const candidateLevels: QrErrorCorrectionLevel[] =
    preferredEcl === "L" ? ["L"] : [preferredEcl, "L"];

  let chosenVersion = -1;
  let chosenEcl: QrErrorCorrectionLevel = preferredEcl;

  outer: for (const ecl of candidateLevels) {
    for (let v = 1; v <= 40; v += 1) {
      const capacityBits = getNumDataCodewords(v, ecl) * 8;
      const requiredBits = 4 + charCountBitsForByteMode(v) + utf8Bytes.length * 8;
      if (requiredBits <= capacityBits) {
        chosenVersion = v;
        chosenEcl = ecl;
        break outer;
      }
    }
  }

  if (chosenVersion === -1) {
    throw new RangeError(`QR payload exceeds maximum capacity (${utf8Bytes.length} bytes).`);
  }

  const dataCapacityCodewords = getNumDataCodewords(chosenVersion, chosenEcl);
  const dataCapacityBits = dataCapacityCodewords * 8;
  const bitBuffer: number[] = [];

  // Byte mode indicator (0100) + character count + payload bytes
  appendBits(0b0100, 4, bitBuffer);
  appendBits(utf8Bytes.length, charCountBitsForByteMode(chosenVersion), bitBuffer);
  for (const b of utf8Bytes) {
    appendBits(b, 8, bitBuffer);
  }

  // Terminator (up to 4 zero bits) + byte-alignment zero bits + 0xEC/0x11 pad bytes
  appendBits(0, Math.min(4, dataCapacityBits - bitBuffer.length), bitBuffer);
  appendBits(0, (8 - (bitBuffer.length % 8)) % 8, bitBuffer);
  for (let padByte = 0xec; bitBuffer.length < dataCapacityBits; padByte ^= 0xec ^ 0x11) {
    appendBits(padByte, 8, bitBuffer);
  }

  const dataCodewords = new Uint8Array(dataCapacityCodewords);
  for (let i = 0; i < bitBuffer.length; i += 1) {
    dataCodewords[i >>> 3]! |= bitBuffer[i]! << (7 - (i & 7));
  }

  const allCodewords = addEccAndInterleave(dataCodewords, chosenVersion, chosenEcl);
  const grid = createFunctionGrid(chosenVersion);
  drawCodewords(grid.modules, grid.isFunction, grid.size, allCodewords);

  let bestMask = 0;
  let minPenalty = Number.POSITIVE_INFINITY;
  for (let mask = 0; mask < 8; mask += 1) {
    applyMask(grid.modules, grid.isFunction, grid.size, mask);
    drawFormatBits(grid.modules, grid.size, chosenEcl, mask);
    const penalty = computePenaltyScore(grid.modules, grid.size);
    if (penalty < minPenalty) {
      minPenalty = penalty;
      bestMask = mask;
    }
    applyMask(grid.modules, grid.isFunction, grid.size, mask);
  }

  applyMask(grid.modules, grid.isFunction, grid.size, bestMask);
  drawFormatBits(grid.modules, grid.size, chosenEcl, bestMask);

  return {
    version: chosenVersion,
    size: grid.size,
    errorCorrectionLevel: chosenEcl,
    mask: bestMask,
    modules: grid.modules,
  };
}

function escapeXmlAttr(value: string): string {
  return value
    .replaceAll("&", "&amp;")
    .replaceAll('"', "&quot;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;");
}

/**
 * Renders a QR matrix into compact SVG `<path>` run-length subpaths and standalone inline `<svg>`.
 * Uses horizontal run-length merging to eliminate sub-pixel anti-aliasing seams between dark cells.
 */
export function renderQrSvg(
  text: string,
  options?: {
    margin?: number;
    errorCorrectionLevel?: QrErrorCorrectionLevel;
    ariaLabel?: string;
  },
): QrSvgRenderResult {
  const margin = Math.max(2, Math.trunc(options?.margin ?? 4));
  const matrix = encodeQrMatrix(text, options?.errorCorrectionLevel ?? "M");
  const viewBoxSize = matrix.size + margin * 2;
  const segments: string[] = [];

  for (let y = 0; y < matrix.size; y += 1) {
    const row = matrix.modules[y]!;
    let x = 0;
    while (x < matrix.size) {
      if (!row[x]) {
        x += 1;
        continue;
      }
      let runLen = 1;
      while (x + runLen < matrix.size && row[x + runLen]) {
        runLen += 1;
      }
      segments.push(`M${x + margin} ${y + margin}h${runLen}v1h-${runLen}Z`);
      x += runLen;
    }
  }

  const pathData = segments.join("");
  const labelAttr = options?.ariaLabel
    ? ` role="img" aria-label="${escapeXmlAttr(options.ariaLabel)}"`
    : ' role="img"';
  const svgMarkup =
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${viewBoxSize} ${viewBoxSize}" shape-rendering="crispEdges"${labelAttr}>` +
    `<rect width="100%" height="100%" fill="Canvas"/>` +
    `<path d="${pathData}" fill="currentColor"/>` +
    `</svg>`;

  return {
    ...matrix,
    margin,
    viewBoxSize,
    pathData,
    svgMarkup,
  };
}
