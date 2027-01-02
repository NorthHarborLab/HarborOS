import type { DesktopHostGateway } from "@mistyberry/desktop-sdk";
import { engines } from "./definitions/constants";
import type { Client, Confirmation, Engine, Site, SiteDraft } from "./definitions/types";
import { siteDraft, siteInput } from "./definitions/fields";

export function saveSite(api: DesktopHostGateway, draft: SiteDraft, site?: Site) {
  const input = siteInput(draft);
  return site
    ? api.updateSite(site.id, { ...input, version: site.version })
    : api.createSite(input);
}

export async function confirmChange(api: DesktopHostGateway, action: Confirmation) {
  const { id, version } = action.target;
  switch (action.kind) {
    case "deleteCertificate":
      await api.deleteCertificate(id, version);
      return "证书已删除";
    case "toggleAutoRenew": {
      const next = !action.target.autoRenew;
      await api.updateCertificateRenewal(id, {
        autoRenew: next,
        renewBeforeDays: action.target.renewBeforeDays || 30,
        version,
      });
      return `已${next ? "开启" : "关闭"}证书自动续期`;
    }
    case "deleteSite":
      await api.deleteSite(id, version);
      return "站点已删除，请应用配置使更改生效";
    case "toggle": {
      const draft = siteDraft(action.target);
      draft.enabled = !draft.enabled;
      await saveSite(api, draft, action.target);
      return `站点已${draft.enabled ? "启用" : "停用"}，请应用配置使更改生效`;
    }
  }
}

export function gatewayError(error: unknown, importing = false) {
  if (error && typeof error === "object") {
    if ("code" in error && error.code === "gateway_certificate_in_use")
      return "证书仍被站点引用，请先解除关联再删除";
    if ("code" in error && error.code === "gateway_site_exists")
      return "域名或别名与监听端口已被其他站点占用";
    if ("code" in error && error.code === "gateway_reserved_port")
      return "不能使用 MistyBerry 宿主自身保留端口（8080/8081/8082）";
    if ("code" in error && error.code === "gateway_port_protocol_conflict")
      return "同一监听端口不能混用 HTTP 与 TLS 站点";
    if ("status" in error && error.status === 409)
      return "数据已更改或存在冲突，请关闭弹窗并刷新后重试";
  }
  if (importing) return "导入失败，请核对 PEM 证书与私钥是否匹配，并检查管理权限";
  return error instanceof Error ? error.message : "网关请求失败，请稍后重试";
}

export async function applyConfig(
  client: Pick<Client, "hostGateway" | "sudo">,
  engine: Engine,
  canManage: () => boolean,
) {
  if (engine === "builtin") {
    const result = await client.hostGateway.apply(engine);
    if (!result.applied || !result.reloaded)
      throw new Error(result.message || "内置网关应用失败，请检查端口占用与权限");
    return result.message || "内置网关已热更新生效";
  }
  let result;
  try {
    result = await client.hostGateway.apply(engine);
  } catch (error) {
    if (
      !error ||
      typeof error !== "object" ||
      !("code" in error) ||
      error.code !== "sudo_elevation_required"
    )
      throw error;
    const status = await client.sudo.requestElevation(`应用并重载 ${engines[engine]} 网关配置`);
    if (!status.elevated || !canManage()) throw new Error("未获得应用配置所需权限");
    result = await client.hostGateway.apply(engine);
  }
  if (!result.applied || !result.reloaded)
    throw new Error(result.message || "未完成配置应用与重载，请检查引擎及宿主机权限");
  return result.message || "配置已应用并重载";
}
