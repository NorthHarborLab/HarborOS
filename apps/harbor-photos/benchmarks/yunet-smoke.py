"""Optional development-only smoke benchmark. No network, media export, or accuracy claims."""
import hashlib
import json
from pathlib import Path
import resource
import sys
import time
import cv2
import numpy as np

root = Path(sys.argv[1])
demo = Path(__file__).resolve().parents[1] / "web/node_modules/@vladmandic/face-api/demo"


def verified(name, digest):
    path = root / name
    if path.is_symlink() or hashlib.sha256(path.read_bytes()).hexdigest() != digest:
        raise ValueError("Unexpected model")
    return str(path)


cv2.setNumThreads(1)
detector = verified("face_detection_yunet_2023mar.onnx",
                    "8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4")
encoder = verified("face_recognition_sface_2021dec.onnx",
                   "0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79")
start = time.monotonic()
count = 0
for i in range(1, 7):
    image = cv2.imread(str(demo / f"sample{i}.jpg"))
    scale = min(1, 1024 / max(image.shape[:2]))
    image = cv2.resize(image, (0, 0), fx=scale, fy=scale)
    net = cv2.FaceDetectorYN.create(detector, "", image.shape[1::-1], 0.90)
    model = cv2.FaceRecognizerSF.create(encoder, "")
    _, faces = net.detect(image)
    for face in ([] if faces is None else faces):
        feature = model.feature(model.alignCrop(image, face))
        if feature.size != 128 or not np.isfinite(feature).all():
            raise ValueError("Invalid feature")
        count += 1
    del net, model
print(json.dumps(dict(name="YuNet+SFace", frames=6, detections=count,
                      reloadTotalMs=round(1000 * (time.monotonic() - start)),
                      peakKiB=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)))
