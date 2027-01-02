#!/usr/bin/env bash
set -euo pipefail

if (( $# != 0 )); then
  echo "Usage: $0" >&2
  exit 2
fi


root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
stage="$root/stage"
if [[ -n "${MISTYBERRY_STAGE_PARENT:-}" ]]; then
  stage="$MISTYBERRY_STAGE_PARENT/$(basename "$root")"
  mkdir "$stage"
fi
dotnet restore "$root/server/MistyBerry.Photos.Server.csproj" --locked-mode -r linux-x64
dotnet publish "$root/server/MistyBerry.Photos.Server.csproj" -c Release -r linux-x64 --no-restore
(
  cd "$root/web"
  pnpm install --frozen-lockfile --prefer-offline --ignore-scripts
  pnpm run build
)

# Stage only the server, its native SQLite runtime and the current web build.
if [[ "$stage" == "$root/stage" ]]; then
  rm -rf -- "$stage"
fi
mkdir -p "$stage/server/linux-x64"
install -m 755 "$root/server/bin/Release/net11.0/linux-x64/publish/mistyberry-photos-server" "$stage/server/linux-x64/"
install -m 644 "$root/server/bin/Release/net11.0/linux-x64/publish/libe_sqlite3.so" "$stage/server/linux-x64/"
cp -R "$root/web/dist" "$stage/web"
cp "$root/manifest.json" "$stage/manifest.json"

worker="$stage/server/linux-x64"
face="$root/web/node_modules/@vladmandic/face-api"
install -m644 "$root/worker/analyze.mjs" "$worker/"
install -m644 "$root/worker/frames.mjs" "$worker/"
install -m644 "$root/worker/details.mjs" "$worker/"
install -m644 "$face/dist/face-api.esm.js" "$worker/face.mjs"
install -m644 "$root/web/node_modules/exifr/dist/full.esm.mjs" "$worker/exif.mjs"
install -m644 "$root/web/src/face-quality.mjs" "$root/web/src/scene-colors.mjs" "$worker/"
install -m644 "$face/LICENSE" "$worker/face-api-LICENSE.txt"
for net in tiny_face_detector ssd_mobilenetv1 face_landmark_68_tiny face_recognition; do
  install -m644 "$face/model/${net}_model.bin" "$face/model/${net}_model-weights_manifest.json" "$worker/"
done
install -m644 "$root/worker/semantic.mjs" "$worker/"
bash "$root/worker/stage-privacy.sh" "$worker"
