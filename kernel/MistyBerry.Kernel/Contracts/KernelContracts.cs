using System.Text.Json.Serialization;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 描述微内核存活与就绪探针响应结构
/// </summary>
/// <param name="Status">健康状态文本 (ok 或 degraded)</param>
/// <param name="Version">微内核版本号</param>
/// <param name="CoreDatabaseReady">核心 SQLite 数据库是否已迁移并可读写</param>
/// <param name="TimestampUnixMs">当前服务器 UTC 毫秒时间戳</param>
public sealed record HealthResponse(
    string Status,
    string Version,
    bool CoreDatabaseReady,
    long TimestampUnixMs);

/// <summary>
/// 描述下发给桌面 Shell 的动态三源地址与传输安全上下文配置
/// </summary>
/// <param name="OsName">操作系统产品名称</param>
/// <param name="Version">微内核版本号</param>
/// <param name="ShellOrigin">当前请求对应的主管理源 Origin</param>
/// <param name="PackageOrigin">按当前请求 Host/IP 动态对齐的跨源软件包沙箱 Origin</param>
/// <param name="DevPreviewOrigin">按当前请求 Host/IP 动态对齐的本地开发预览 Origin</param>
/// <param name="IsHttps">当前连接是否为 HTTPS 加密传输 (决定前端 Cookie Secure 与 WebAuthn 可用提示)</param>
public sealed record DesktopConfigResponse(
    string OsName,
    string Version,
    string ShellOrigin,
    string PackageOrigin,
    string DevPreviewOrigin,
    bool IsHttps);

/// <summary>
/// 描述统一机器可读 API 错误响应体
/// </summary>
/// <param name="Code">稳定错误标识</param>
/// <param name="Message">面向客户端的中文错误说明</param>
public sealed record KernelErrorResponse(
    string Code,
    string Message);

/// <summary>
/// 为 MistyBerry.Kernel Minimal APIs 提供零反射 Native AOT JSON 源生成序列化上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    WriteIndented = false)]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerryWidgetDefinition[]))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerryFileHandlerDefinition[]))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerryAppServiceDefinition))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerryAppServiceDefinition[]))]
[JsonSerializable(typeof(DesktopAppServiceDto))]
[JsonSerializable(typeof(DesktopAppServiceDto[]))]
[JsonSerializable(typeof(DesktopAppServicesResponse))]
[JsonSerializable(typeof(SecretGrantAppInput))]
[JsonSerializable(typeof(SessionDto[]))]
[JsonSerializable(typeof(PackageSourceDto))]
[JsonSerializable(typeof(UpsertPackageSourceInput))]
[JsonSerializable(typeof(MistyBerryRepositoryPackageItemDto))]
[JsonSerializable(typeof(MistyBerryRepositoryIndexDto))]
[JsonSerializable(typeof(InstallSourcePackageInput))]
[JsonSerializable(typeof(SourceDownloadDto))]
[JsonSerializable(typeof(UpdateProfileRequest))]
[JsonSerializable(typeof(ProfileResponse))]
[JsonSerializable(typeof(UploadAvatarRequest))]
[JsonSerializable(typeof(SessionDto))]
[JsonSerializable(typeof(SystemStatusResponse))]
[JsonSerializable(typeof(SystemSettingsDto))]
[JsonSerializable(typeof(HealthResponse))]
[JsonSerializable(typeof(DesktopConfigResponse))]
[JsonSerializable(typeof(KernelErrorResponse))]
[JsonSerializable(typeof(BootstrapStatusResponse))]
[JsonSerializable(typeof(BootstrapRequest))]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(PreferencesRequest))]
[JsonSerializable(typeof(PasswordRequest))]
[JsonSerializable(typeof(SudoRequest))]
[JsonSerializable(typeof(TotpSetupResponse))]
[JsonSerializable(typeof(TotpEnableRequest))]
[JsonSerializable(typeof(TotpDisableRequest))]
[JsonSerializable(typeof(AuthMeResponse))]
[JsonSerializable(typeof(AppNavigationCategoryDto))]
[JsonSerializable(typeof(AppNavigationDto))]
[JsonSerializable(typeof(ClearInboxRequest))]
[JsonSerializable(typeof(DesktopCatalogItemDto))]
[JsonSerializable(typeof(DesktopCatalogItemDto[]))]
[JsonSerializable(typeof(DesktopCatalogResponse))]
[JsonSerializable(typeof(DesktopStorageEntryDto))]
[JsonSerializable(typeof(DesktopStorageResponse))]
[JsonSerializable(typeof(DesktopMutationDto))]
[JsonSerializable(typeof(DesktopMutationRequest))]
[JsonSerializable(typeof(DesktopMutationResponse))]
[JsonSerializable(typeof(AssignableAppOptionDto))]
[JsonSerializable(typeof(AdminUserItemDto))]
[JsonSerializable(typeof(AdminUsersResponse))]
[JsonSerializable(typeof(CreateUserRequest))]
[JsonSerializable(typeof(UpdateUserRequest))]
[JsonSerializable(typeof(ResetPasswordRequest))]
[JsonSerializable(typeof(LinuxUserSyncResponse))]
[JsonSerializable(typeof(SecretRecordDto))]
[JsonSerializable(typeof(SecretRevealDto))]
[JsonSerializable(typeof(SecretInput))]
[JsonSerializable(typeof(SecretFolderCreateInput))]
[JsonSerializable(typeof(SecretFolderRenameInput))]
[JsonSerializable(typeof(SecretFolderMutationResult))]
[JsonSerializable(typeof(AuditEventDto))]
[JsonSerializable(typeof(AuditMonths))]
[JsonSerializable(typeof(AuditPage))]
[JsonSerializable(typeof(CronJobDto))]
[JsonSerializable(typeof(CronRunDto))]
[JsonSerializable(typeof(JobInput))]
[JsonSerializable(typeof(NotificationChannelDto))]
[JsonSerializable(typeof(ChannelInput))]
[JsonSerializable(typeof(NotificationChannelTestInput))]
[JsonSerializable(typeof(NotificationChannelTestResultDto))]
[JsonSerializable(typeof(NotificationLevelPolicyDto))]
[JsonSerializable(typeof(NotificationLevelPolicyDto[]))]
[JsonSerializable(typeof(NotificationLevelPolicyInput))]
[JsonSerializable(typeof(NotificationRecipientOptionDto))]
[JsonSerializable(typeof(NotificationRecipientOptionDto[]))]
[JsonSerializable(typeof(TelegramBindingChallengeDto))]
[JsonSerializable(typeof(TelegramBindingVerifyDto))]
[JsonSerializable(typeof(TelegramSendMessagePayload))]
[JsonSerializable(typeof(NotificationInput))]
[JsonSerializable(typeof(InboxMessageDto))]
[JsonSerializable(typeof(InboxPage))]
[JsonSerializable(typeof(AiProviderDto))]
[JsonSerializable(typeof(ProviderInput))]
[JsonSerializable(typeof(AiModelDto))]
[JsonSerializable(typeof(ModelInput))]
[JsonSerializable(typeof(AiConfig))]
[JsonSerializable(typeof(AiCliEngineConfigItem))]
[JsonSerializable(typeof(AiCliEngineConfigItem[]))]
[JsonSerializable(typeof(AiCliEnginesConfigUpdateRequest))]
[JsonSerializable(typeof(AiCliEngineProbeItemDto))]
[JsonSerializable(typeof(AiCliEnginesResultDto))]
[JsonSerializable(typeof(AiCliModelOptionDto))]
[JsonSerializable(typeof(AiCliCommandDto))]
[JsonSerializable(typeof(AiCliQuotaWindowDto))]
[JsonSerializable(typeof(AiCliCatalogDto))]
[JsonSerializable(typeof(AiCliEngineQuotaStatusDto))]
[JsonSerializable(typeof(AiCliQuotasResultDto))]
[JsonSerializable(typeof(AiCliHookInfoDto))]
[JsonSerializable(typeof(AiCliExtensionItemDto))]
[JsonSerializable(typeof(AiCliExtensionsResultDto))]
[JsonSerializable(typeof(AiCliExtensionChangeRequest))]
[JsonSerializable(typeof(AiCliExtensionChangeResultDto))]
[JsonSerializable(typeof(AiCliExtensionLifecycleRequest))]
[JsonSerializable(typeof(AiCliExtensionLifecycleResultDto))]
[JsonSerializable(typeof(AiInvocationDto))]
[JsonSerializable(typeof(AiLedger))]
[JsonSerializable(typeof(AiChatMessageInput))]
[JsonSerializable(typeof(ChatInput))]
[JsonSerializable(typeof(AiChatCompletionDto))]
[JsonSerializable(typeof(UpstreamRequest))]
[JsonSerializable(typeof(UpstreamResponse))]
[JsonSerializable(typeof(UpstreamChoice))]
[JsonSerializable(typeof(UpstreamUsage))]
[JsonSerializable(typeof(SecretList))]
[JsonSerializable(typeof(JobList))]
[JsonSerializable(typeof(RunList))]
[JsonSerializable(typeof(ChannelList))]
[JsonSerializable(typeof(FileEntryDto))]
[JsonSerializable(typeof(FileListResponse))]
[JsonSerializable(typeof(FileTextDto))]
[JsonSerializable(typeof(SaveFileTextInput))]
[JsonSerializable(typeof(CreateDirectoryInput))]
[JsonSerializable(typeof(RenameFileInput))]
[JsonSerializable(typeof(UploadFileBase64Input))]
[JsonSerializable(typeof(ZipOperationInput))]
[JsonSerializable(typeof(StorageBucketDto))]
[JsonSerializable(typeof(StorageBucketInput))]
[JsonSerializable(typeof(StorageBucketList))]
[JsonSerializable(typeof(HostMountUsageDto))]
[JsonSerializable(typeof(HostNetThroughputDto))]
[JsonSerializable(typeof(HostThermalSensorDto))]
[JsonSerializable(typeof(HostProcessItemDto))]
[JsonSerializable(typeof(HostResourcesSnapshotDto))]
[JsonSerializable(typeof(ProcessSignalInput))]
[JsonSerializable(typeof(HostServiceListResponse))]
[JsonSerializable(typeof(MistyBerry.HostBridge.HostServiceDetailEntry))]
[JsonSerializable(typeof(HostUnitLogsResponse))]
[JsonSerializable(typeof(HostServiceActionInput))]
[JsonSerializable(typeof(MistyBerry.HostBridge.HostActionResultPayload))]
[JsonSerializable(typeof(MistyBerry.HostBridge.HostAptActionPayload))]
[JsonSerializable(typeof(MistyBerry.HostBridge.HostJournalVacuumPayload))]
[JsonSerializable(typeof(AptPackageListResponse))]
[JsonSerializable(typeof(AptSourceListResponse))]
[JsonSerializable(typeof(AptOperationLogDto))]
[JsonSerializable(typeof(AptOperationLogListResponse))]
[JsonSerializable(typeof(SystemJournalResponse))]
[JsonSerializable(typeof(ToolchainInspectionResponse))]
[JsonSerializable(typeof(NetworkInterfaceAddressDto))]
[JsonSerializable(typeof(ListeningPortDto))]
[JsonSerializable(typeof(HostNetworkSnapshotDto))]
[JsonSerializable(typeof(DevPreviewTicketInput))]
[JsonSerializable(typeof(DevPreviewTicketDto))]
[JsonSerializable(typeof(SshProfileDto))]
[JsonSerializable(typeof(SshProfileInput))]
[JsonSerializable(typeof(SshProfileListResponse))]
[JsonSerializable(typeof(TerminalTicketInput))]
[JsonSerializable(typeof(TerminalTicketDto))]
[JsonSerializable(typeof(TerminalWsFrame))]
[JsonSerializable(typeof(FirewallRuleDto))]
[JsonSerializable(typeof(FirewallRuleInput))]
[JsonSerializable(typeof(FirewallApplyInput))]
[JsonSerializable(typeof(FirewallStateDto))]
[JsonSerializable(typeof(MistyBerry.HostBridge.HostFirewallPendingPayload))]
[JsonSerializable(typeof(GatewayRouteDto))]
[JsonSerializable(typeof(GatewayRouteInput))]
[JsonSerializable(typeof(GatewayRouteListResponse))]
[JsonSerializable(typeof(GatewayProbeResultDto))]
[JsonSerializable(typeof(GatewayConfigPreviewDto))]
[JsonSerializable(typeof(BackupRecordDto))]
[JsonSerializable(typeof(CreateBackupInput))]
[JsonSerializable(typeof(VerifyBackupInput))]
[JsonSerializable(typeof(BackupVerifyResultDto))]
[JsonSerializable(typeof(BackupListResponse))]
[JsonSerializable(typeof(MistyBerry.HostBridge.Disks.HostStorageTopologySnapshot))]
[JsonSerializable(typeof(MistyBerry.HostBridge.Disks.HostSmartDeviceReport))]
[JsonSerializable(typeof(MistyBerry.HostBridge.Disks.HostSmartReadRequest))]
[JsonSerializable(typeof(MistyBerry.HostBridge.Disks.HostDiskOperationPreviewRequest))]
[JsonSerializable(typeof(MistyBerry.HostBridge.Disks.HostDiskOperationPreviewResult))]
[JsonSerializable(typeof(MistyBerry.HostBridge.Disks.HostDiskOperationSubmitRequest))]
[JsonSerializable(typeof(MistyBerry.HostBridge.Disks.HostDiskOperationExecutionResult))]
[JsonSerializable(typeof(HostSmartReportListResponse))]
[JsonSerializable(typeof(HostDiskJournalListResponse))]
[JsonSerializable(typeof(HostSmartDecodedAttributeDto))]
[JsonSerializable(typeof(HostSmartDecodedAttributeDto[]))]
[JsonSerializable(typeof(HostDiskAssetDto))]
[JsonSerializable(typeof(HostDiskAlertDto))]
[JsonSerializable(typeof(HostDiskInspectionSettingsDto))]
[JsonSerializable(typeof(HostSmartOverviewDto))]
[JsonSerializable(typeof(HostSmartSnapshotDto))]
[JsonSerializable(typeof(HostSmartSnapshotDto[]))]
[JsonSerializable(typeof(HostSmartProbeInput))]
[JsonSerializable(typeof(HostSmartSelfTestResultDto))]
[JsonSerializable(typeof(HostSmartDictionaryItemDto))]
[JsonSerializable(typeof(HostSmartDictionaryItemDto[]))]
[JsonSerializable(typeof(HostSmartDictionaryPageDto))]
[JsonSerializable(typeof(SaveHostSmartDictionaryInput))]
[JsonSerializable(typeof(SaveHostDiskInspectionSettingsInput))]
[JsonSerializable(typeof(HostServiceFavoritesResponse))]
[JsonSerializable(typeof(HostServiceFavoriteInput))]
[JsonSerializable(typeof(HostServiceFavoriteResultDto))]
[JsonSerializable(typeof(MistyBerry.HostBridge.Disks.HostSmartSelfTestRequest))]
[JsonSerializable(typeof(InstalledAppDto))]
[JsonSerializable(typeof(StoreCatalogPackageDto))]
[JsonSerializable(typeof(TrustedPublisherDto))]
[JsonSerializable(typeof(AppStoreOverviewResponse))]
[JsonSerializable(typeof(MbpkgPreflightInput))]
[JsonSerializable(typeof(MbpkgPreflightResponse))]
[JsonSerializable(typeof(MistyBerry.HostBridge.HostAptDependencyStatus))]
[JsonSerializable(typeof(MistyBerry.HostBridge.HostAptDependencyStatus[]))]
[JsonSerializable(typeof(InstallMbpkgUploadInput))]
[JsonSerializable(typeof(InstallCatalogMbpkgInput))]
[JsonSerializable(typeof(UpdateInstalledAppInput))]
[JsonSerializable(typeof(AppRuntimeActionInput))]
[JsonSerializable(typeof(TrustPublisherInput))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonObject))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonArray))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonNode))]
[JsonSerializable(typeof(TerminalLaunch))]
[JsonSerializable(typeof(MistyBerry.Kernel.Packages.FileGrantStore.Grant))]
[JsonSerializable(typeof(float[]))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkAiStreamChunk))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkAiCliTurnEvent))]
[JsonSerializable(typeof(DesktopHostFirewallRuleDto))]
[JsonSerializable(typeof(DesktopHostFirewallRuleDto[]))]
[JsonSerializable(typeof(DesktopHostFirewallChainDto))]
[JsonSerializable(typeof(DesktopHostFirewallChainDto[]))]
[JsonSerializable(typeof(DesktopHostFirewallPendingRollbackDto))]
[JsonSerializable(typeof(DesktopHostFirewallStateDto))]
[JsonSerializable(typeof(HostFirewallRuleMutationDto))]
[JsonSerializable(typeof(HostFirewallRuleMutationDto[]))]
[JsonSerializable(typeof(HostFirewallChainMutationDto))]
[JsonSerializable(typeof(HostFirewallChainMutationDto[]))]
[JsonSerializable(typeof(HostFirewallMutationRequest))]
[JsonSerializable(typeof(DesktopHostFirewallPreviewResultDto))]
[JsonSerializable(typeof(DesktopHostFirewallApplyResultDto))]
[JsonSerializable(typeof(ConfirmHostFirewallRequest))]
[JsonSerializable(typeof(DesktopHostFirewallConfirmResultDto))]
[JsonSerializable(typeof(RollbackHostFirewallRequest))]
[JsonSerializable(typeof(DesktopHostFirewallRollbackResultDto))]
public sealed partial class KernelJsonContext : JsonSerializerContext
{
}

/// <summary>
/// 为桌面目录提供忽略空可选字段的零反射 JSON 序列化上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(DesktopCatalogResponse))]
public sealed partial class DesktopCatalogJsonContext : JsonSerializerContext
{
}
