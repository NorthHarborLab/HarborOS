#!/usr/bin/env node
// Local CPU WordPiece text embedding worker for MistyBerry LocalTextEmbeddingEngine.
// Runs strictly offline inside a controlled process pool; never sends text over the network.
import { readFileSync } from "node:fs";
import { cpus } from "node:os";
import { dirname, join, resolve } from "node:path";
import { createInterface } from "node:readline";
import { fileURLToPath } from "node:url";
import ort from "./ort/dist/index.js";

const scriptDir = dirname(fileURLToPath(import.meta.url));
const weightsPath = process.env.MISTYBERRY_EMBEDDING_WEIGHTS
  ? resolve(process.env.MISTYBERRY_EMBEDDING_WEIGHTS)
  : join(scriptDir, "model.onnx");
const vocabPath = process.env.MISTYBERRY_EMBEDDING_VOCAB
  ? resolve(process.env.MISTYBERRY_EMBEDDING_VOCAB)
  : join(scriptDir, "vocab.txt");
const maxLength = Math.min(512, Math.max(16, Number(process.env.MISTYBERRY_EMBEDDING_MAX_LENGTH ?? 512)));

const words = readFileSync(vocabPath, "utf8").trimEnd().split(/\r?\n/);
const clsId = words.indexOf("[CLS]");
const sepId = words.indexOf("[SEP]");
const unkId = words.indexOf("[UNK]");
const padId = words.indexOf("[PAD]");
if (clsId < 0 || sepId < 0 || unkId < 0 || padId < 0) {
  throw new Error("Invalid WordPiece vocabulary: missing special tokens");
}

const vocabulary = new Map(words.map((word, index) => [word, index]));

// BERT BasicTokenizer + greedy longest-prefix WordPiece tokenizer.
function tokenize(input) {
  const ids = [clsId];
  const cleaned = String(input ?? "")
    .normalize("NFD")
    .toLowerCase()
    .replace(/\p{Mn}/gu, "")
    .replace(/[\t\n\r]/g, " ")
    .replace(/[\p{C}\ufffd]/gu, "")
    .replace(/([\p{Script=Han}\p{P}!-/:-@[-`{-~])/gu, " $1 ")
    .trim();
  if (cleaned.length > 0) {
    for (const word of cleaned.split(/\s+/)) {
      const chars = Array.from(word);
      const part = [];
      let start = 0;
      while (start < chars.length) {
        let end = chars.length;
        let id;
        while (end > start) {
          const piece = (start > 0 ? "##" : "") + chars.slice(start, end).join("");
          id = vocabulary.get(piece);
          if (id !== undefined) {
            break;
          }
          end--;
        }
        if (id === undefined) {
          part.splice(0, part.length, unkId);
          break;
        }
        part.push(id);
        start = end;
      }
      ids.push(...part);
      if (ids.length >= maxLength - 1) {
        break;
      }
    }
  }
  const truncated = ids.slice(0, maxLength - 1);
  truncated.push(sepId);
  return truncated;
}

function l2Normalize(vec) {
  let normSq = 0;
  for (let i = 0; i < vec.length; i++) {
    normSq += vec[i] * vec[i];
  }
  const norm = Math.sqrt(normSq);
  if (!Number.isFinite(norm) || norm === 0) {
    return vec;
  }
  const out = new Array(vec.length);
  for (let i = 0; i < vec.length; i++) {
    out[i] = vec[i] / norm;
  }
  return out;
}

const session = await ort.InferenceSession.create(weightsPath, {
  executionProviders: ["cpu"],
  intraOpNumThreads: Math.min(4, Math.max(1, cpus().length)),
  interOpNumThreads: 1,
  enableCpuMemArena: false,
});

const inputNames = new Set(session.inputNames);
const preferredOutput = session.outputNames.includes("sentence_embedding")
  ? "sentence_embedding"
  : session.outputNames[0];

const rl = createInterface({ input: process.stdin, crlfDelay: Infinity });
for await (const line of rl) {
  const trimmed = line.trim();
  if (!trimmed) {
    continue;
  }
  const req = JSON.parse(trimmed);
  const texts = Array.isArray(req.texts) ? req.texts : [];
  if (texts.length === 0) {
    process.stdout.write(JSON.stringify({ vectors: [], tokens: 0 }) + "\n");
    continue;
  }

  const encoded = texts.map(tokenize);
  const batchSize = encoded.length;
  let seqLen = 0;
  let totalTokens = 0;
  for (const seq of encoded) {
    totalTokens += seq.length;
    if (seq.length > seqLen) {
      seqLen = seq.length;
    }
  }

  const inputIds = new BigInt64Array(batchSize * seqLen);
  const attentionMask = new BigInt64Array(batchSize * seqLen);
  const tokenTypeIds = new BigInt64Array(batchSize * seqLen);
  inputIds.fill(BigInt(padId));

  for (let b = 0; b < batchSize; b++) {
    const seq = encoded[b];
    const offset = b * seqLen;
    for (let t = 0; t < seq.length; t++) {
      inputIds[offset + t] = BigInt(seq[t]);
      attentionMask[offset + t] = 1n;
    }
  }

  const feeds = {
    input_ids: new ort.Tensor("int64", inputIds, [batchSize, seqLen]),
  };
  if (inputNames.has("attention_mask")) {
    feeds.attention_mask = new ort.Tensor("int64", attentionMask, [batchSize, seqLen]);
  }
  if (inputNames.has("token_type_ids")) {
    feeds.token_type_ids = new ort.Tensor("int64", tokenTypeIds, [batchSize, seqLen]);
  }

  const outputs = await session.run(feeds);
  const tensor = outputs[preferredOutput];
  const dims = tensor.dims;
  const data = tensor.data;
  const vectors = new Array(batchSize);

  if (dims.length === 3) {
    // [batch, seqLen, hidden] -> CLS token pooling (index 0).
    const hidden = dims[2];
    const stride = dims[1] * hidden;
    for (let b = 0; b < batchSize; b++) {
      const start = b * stride;
      const raw = new Array(hidden);
      for (let h = 0; h < hidden; h++) {
        raw[h] = Number(data[start + h]);
      }
      vectors[b] = l2Normalize(raw);
    }
  } else if (dims.length === 2) {
    // [batch, hidden] -> direct sentence embedding.
    const hidden = dims[1];
    for (let b = 0; b < batchSize; b++) {
      const start = b * hidden;
      const raw = new Array(hidden);
      for (let h = 0; h < hidden; h++) {
        raw[h] = Number(data[start + h]);
      }
      vectors[b] = l2Normalize(raw);
    }
  } else {
    throw new Error(`Unsupported embedding output shape: ${dims.join("x")}`);
  }

  process.stdout.write(JSON.stringify({ vectors, tokens: totalTokens }) + "\n");
}
