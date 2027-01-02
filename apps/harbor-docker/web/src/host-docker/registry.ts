import type { DesktopHostDockerImageItem } from "@mistyberry/desktop-sdk";
import type { RegistryReference } from "./definitions/types";

export function registryReferences(
  images: readonly DesktopHostDockerImageItem[],
): RegistryReference[] {
  const results = new Map<string, RegistryReference>();
  for (const image of images) {
    const tags = image.repoTags.filter((tag) => tag && !tag.includes("<none>"));
    const taggedRepositories = new Set(tags.map((tag) => tag.replace(/:[^/]+$/, "")));
    const digests = image.repoDigests.filter(
      (digest) =>
        digest.includes("@") &&
        !digest.includes("<none>") &&
        !taggedRepositories.has(digest.split("@")[0]!),
    );
    for (const reference of [...tags, ...digests]) {
      const digestIndex = reference.indexOf("@");
      const separator = digestIndex >= 0 ? digestIndex : reference.lastIndexOf(":");
      const slash = reference.indexOf("/");
      const hasVersion = separator > reference.lastIndexOf("/");
      const name = hasVersion ? reference.slice(0, separator) : reference;
      const first = reference.slice(0, slash);
      const explicitHost =
        slash > 0 && (first.includes(".") || first.includes(":") || first === "localhost");
      results.set(reference, {
        reference,
        registry: explicitHost ? first : "docker.io",
        repository: explicitHost ? name.slice(slash + 1) : name,
        version: hasVersion ? reference.slice(separator + 1) : "latest",
        sizeBytes: image.sizeBytes,
      });
    }
  }
  return [...results.values()].sort(
    (a, b) => a.registry.localeCompare(b.registry) || a.reference.localeCompare(b.reference),
  );
}

export function localImage(image: DesktopHostDockerImageItem, keyword = "") {
  const references = [...image.repoTags, ...image.repoDigests].filter(
    (ref) => ref && !ref.includes("<none>"),
  );
  const reference = references.find((ref) => ref.toLowerCase().includes(keyword)) ?? references[0];
  if (!reference) return { ...image, name: "<none>", tag: "—", reference };
  const index = reference.includes("@") ? reference.indexOf("@") : reference.lastIndexOf(":");
  const hasVersion = index > reference.lastIndexOf("/");
  return {
    ...image,
    name: hasVersion ? reference.slice(0, index) : reference,
    tag: hasVersion ? reference.slice(index + 1) : "latest",
    reference,
  };
}
