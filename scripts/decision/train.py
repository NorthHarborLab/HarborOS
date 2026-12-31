"""Offline reproducible export only. Python 3.12, numpy 2.3.5, onnx 1.17.0."""
import base64
import hashlib
import json
from pathlib import Path

import numpy as np
import onnx
from onnx import TensorProto as T, helper as h, numpy_helper as nh

# Original synthetic messages, no user data. Each column learns independently.
labels = ["仅本轮", "项目偏好", "待确认"]
groups = [
    "仅本轮 只限这次 这次用英文 本次回答 这轮对话 仅这一次 这一次 临时改成中文 只对这一条生效 就本回合 此次有效 只在本轮 这次就好 仅限当前回答 暂时切换 本次用英文 仅限此次 只用一次 这一回用中文 本轮有效",
    "项目偏好 这个项目默认中文 以后这个项目都用英文 本工程一律中文 此项目始终使用 记住本项目设置 对当前项目永久生效 当前仓库默认用 项目长期偏好 以后本仓库统一 该项目每次都 项目一直使用 作为项目默认值 为本工程保存偏好 以后这个仓库都用 工程长期配置 只在此仓库一直生效 本项目今后 项目固定使用 当前项目的惯例",
    "待确认 先问我 需要确认 还不确定 让我决定 先征求同意 别急着决定 等我确认 稍后再定 再问一次 询问后再用 先别改 等我答复 尚未决定 请先核实 暂不决定 先和我确认 拿不准 我再想想 需要我同意",
    "天气怎么样 打开白板 查看项目 代码审查 本地模型 今天英文怎么说 会议记录 相册照片 项目进度 你好 系统状态 删除文件 生成摘要 这个项目叫什么 查看仓库 列出当前项目 翻译成英文 关闭窗口 中文回答 查看配置",
]
calibration = [
    ("只限本轮使用", 0), ("临时用一下", 0), ("这次换成日语", 0),
    ("这个工程以后统一使用", 1), ("请保存本项目默认偏好", 1), ("当前仓库长期生效", 1),
    ("等我最后确认", 2), ("请先询问我", 2), ("我还没有决定", 2),
    ("项目列表", -1), ("显示英文", -1), ("打开一个项目", -1),
    ("仅本轮或项目偏好", -1), ("项目默认还是先问我", -1), ("未匹配的句子", -1),
]


def grams(s):
    return set(s) | {s[i:i+2] for i in range(len(s)-1)}


rows = [(s, i) for i, group in enumerate(groups) for s in group.split()]
vocab = sorted(set().union(*(grams(s) for s, _ in rows)))


def encode(samples):
    return np.array([[g in grams(s) for g in vocab] + [True] for s, _ in samples], dtype=float)


x = encode(rows)
y = np.array([[i == j for j in range(3)] for _, i in rows], dtype=float)
w = np.zeros((x.shape[1], 3))


def sigmoid(z):
    return 1 / (1 + np.exp(-z))


for _ in range(1200):
    w += 0.08 * (x.T @ (y - sigmoid(x @ w)) - 0.023 * w)
w = w.round(5).astype("float32")


def calibrate(weights):
    scores = sigmoid(encode(calibration) @ weights)
    expected = np.array([i for _, i in calibration])
    best = (-1, 0, 0)
    for threshold in range(25, 86, 5):
        # Prefer a conservative runner-up ceiling on ties. A weak competing
        # class can cross a loose cutoff after integer rounding.
        for second in range(5, min(20, threshold), 5):
            accepted = (scores.max(1) >= threshold/100) & (np.sort(scores)[:, 1] < second/100)
            guesses = np.where(accepted, scores.argmax(1), -1)
            if not np.any(accepted & (guesses != expected)):
                best = max(best, (int(accepted.sum()), threshold, -second))
    if best[0] < 6:
        raise ValueError(("insufficient calibration", best, scores))
    return best[1] / 100, -best[2] / 100


def export(version, quantized):
    scale = np.array(np.max(np.abs(w))/127, dtype="float32")
    matrix = np.rint(w/scale).astype("int8") if quantized else w
    threshold, second = calibrate(matrix * scale if quantized else matrix)
    params = [nh.from_array(matrix, "w")]
    if quantized:
        params.append(nh.from_array(scale, "scale"))
        nodes = [h.make_node("MatMulInteger", ["x", "w"], ["q"]),
                 h.make_node("Cast", ["q"], ["z"], to=T.FLOAT),
                 h.make_node("Mul", ["z", "scale"], ["logits"])]
    else:
        nodes = [h.make_node("MatMul", ["x", "w"], ["logits"])]
    nodes.append(h.make_node("Sigmoid", ["logits"], ["scores"]))
    graph = h.make_graph(nodes, "scope-zh", [
        h.make_tensor_value_info("x", T.UINT8 if quantized else T.FLOAT, [1, len(matrix)])],
        [h.make_tensor_value_info("scores", T.FLOAT, [1, 3])], params)
    model = h.make_model(graph, ir_version=9, opset_imports=[h.make_opsetid("", 13)])
    onnx.checker.check_model(model)
    data = dict(version=version, labels=labels, tokenizer="unicode-1+2-binary-bias-v1",
                tasks=["playground", "preference-scope"], source="scripts/decision/train.py",
                license="LicenseRef-MITNC-1.0-Commercial-Notice", target="linux-x64-sse2",
                maxChars=128, precision="int8" if quantized else "fp32", vocab=vocab,
                threshold=threshold, second=second, model=base64.b64encode(model.SerializeToString()).decode())
    path = Path(__file__).with_name(f"scope-{version}.json")
    raw = (json.dumps(data, ensure_ascii=False, separators=(",", ":")) + "\n").encode()
    path.write_bytes(raw)
    print(path.name, threshold, second, hashlib.sha256(raw).hexdigest())


export("1", False)
export("2", True)
