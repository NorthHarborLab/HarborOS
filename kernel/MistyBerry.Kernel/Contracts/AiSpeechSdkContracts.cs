using System.Text.Json.Serialization;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 描述单个可用语音合成音色的只读公开标识与展示名称
/// </summary>
/// <param name="Id">上游音色唯一标识</param>
/// <param name="Name">本地化或用户可读音色名称</param>
public sealed record MistyBerryAiSpeechVoiceOptionDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name);

/// <summary>
/// 描述单个已启用语音模型及其可用音色列表的脱敏元数据
/// </summary>
/// <param name="LogicalName">系统逻辑模型名称</param>
/// <param name="ProviderProtocol">供应商协议标识 (如 volcengine-speech 或 openai-compatible)</param>
/// <param name="Capabilities">模型能力列表字符串</param>
/// <param name="Voices">可选音色清单</param>
public sealed record MistyBerryAiSpeechModelDto(
    [property: JsonPropertyName("logicalName")] string LogicalName,
    [property: JsonPropertyName("providerProtocol")] string ProviderProtocol,
    [property: JsonPropertyName("capabilities")] string Capabilities,
    [property: JsonPropertyName("voices")] MistyBerryAiSpeechVoiceOptionDto[] Voices);

/// <summary>
/// 描述内核 SDK 返回的可用语音合成与语音转写模型目录
/// </summary>
/// <param name="SynthesisModels">已启用的语音合成模型列表</param>
/// <param name="TranscriptionModels">已启用的语音识别模型列表</param>
public sealed record MistyBerryAiSpeechCatalogResponse(
    [property: JsonPropertyName("synthesisModels")] MistyBerryAiSpeechModelDto[] SynthesisModels,
    [property: JsonPropertyName("transcriptionModels")] MistyBerryAiSpeechModelDto[] TranscriptionModels);

/// <summary>
/// 描述应用通过内核 SDK 发起受控文本转语音合成的请求载荷
/// </summary>
/// <param name="Text">待合成的纯口语文本 (上限 1000 字符)</param>
/// <param name="ModelLogicalName">可选指定语音合成逻辑模型名, 为空时选用首个已启用语音模型</param>
/// <param name="VoiceId">可选指定音色标识, 为空时选用该模型首个配置音色</param>
/// <param name="SpeedRatio">语速倍率 (0.5 到 2.0, 默认 1.0)</param>
/// <param name="Format">目标音频编码格式 (mp3 或 wav, 默认 mp3)</param>
public sealed record MistyBerryAiSpeechSynthesizeRequest(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("modelLogicalName")] string? ModelLogicalName = null,
    [property: JsonPropertyName("voiceId")] string? VoiceId = null,
    [property: JsonPropertyName("speedRatio")] double SpeedRatio = 1.0,
    [property: JsonPropertyName("format")] string Format = "mp3");

/// <summary>
/// 描述内核 SDK 完成预算核销后返回的语音合成音频与计费回执
/// </summary>
/// <param name="ModelLogicalName">实际命中的逻辑模型名称</param>
/// <param name="VoiceId">实际使用的音色标识</param>
/// <param name="MimeType">音频 MIME 类型 (如 audio/mpeg 或 audio/wav)</param>
/// <param name="AudioBase64">编码后的音频二进制 Base64 字符串</param>
/// <param name="CharacterCount">本次计费字符数</param>
/// <param name="CostDecimal">本次结算的美元成本十进制字符串</param>
/// <param name="DurationMs">上游合成耗时毫秒数</param>
public sealed record MistyBerryAiSpeechSynthesizeResponse(
    [property: JsonPropertyName("modelLogicalName")] string ModelLogicalName,
    [property: JsonPropertyName("voiceId")] string VoiceId,
    [property: JsonPropertyName("mimeType")] string MimeType,
    [property: JsonPropertyName("audioBase64")] string AudioBase64,
    [property: JsonPropertyName("characterCount")] int CharacterCount,
    [property: JsonPropertyName("costDecimal")] string CostDecimal,
    [property: JsonPropertyName("durationMs")] long DurationMs);

/// <summary>
/// 描述应用通过内核 SDK 发起受控音频转文字识别的请求载荷
/// </summary>
/// <param name="AudioBase64">待转写音频二进制 Base64 内容 (解码后上限 4 MiB)</param>
/// <param name="MimeType">音频 MIME 类型 (如 audio/webm, audio/wav, audio/ogg)</param>
/// <param name="Language">可选语言提示码 (如 zh 或 en)</param>
/// <param name="ModelLogicalName">可选指定语音转写逻辑模型名</param>
public sealed record MistyBerryAiAudioTranscriptionRequest(
    [property: JsonPropertyName("audioBase64")] string AudioBase64,
    [property: JsonPropertyName("mimeType")] string MimeType = "audio/wav",
    [property: JsonPropertyName("language")] string? Language = null,
    [property: JsonPropertyName("modelLogicalName")] string? ModelLogicalName = null);

/// <summary>
/// 描述内核 SDK 返回的音频转文字结果与计费摘要
/// </summary>
/// <param name="ModelLogicalName">实际命中的逻辑模型名称</param>
/// <param name="Text">识别出的纯文本内容</param>
/// <param name="Language">识别语言代码</param>
/// <param name="CostDecimal">本次结算的美元成本十进制字符串</param>
/// <param name="DurationMs">转写耗时毫秒数</param>
public sealed record MistyBerryAiAudioTranscriptionResponse(
    [property: JsonPropertyName("modelLogicalName")] string ModelLogicalName,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("language")] string? Language,
    [property: JsonPropertyName("costDecimal")] string CostDecimal,
    [property: JsonPropertyName("durationMs")] long DurationMs);

/// <summary>
/// 为内核 SDK 语音合成与语音转写契约注册 Native AOT 零反射 JSON 序列化元数据
/// </summary>
[JsonSerializable(typeof(MistyBerryAiSpeechVoiceOptionDto))]
[JsonSerializable(typeof(MistyBerryAiSpeechVoiceOptionDto[]))]
[JsonSerializable(typeof(MistyBerryAiSpeechModelDto))]
[JsonSerializable(typeof(MistyBerryAiSpeechModelDto[]))]
[JsonSerializable(typeof(MistyBerryAiSpeechCatalogResponse))]
[JsonSerializable(typeof(MistyBerryAiSpeechSynthesizeRequest))]
[JsonSerializable(typeof(MistyBerryAiSpeechSynthesizeResponse))]
[JsonSerializable(typeof(MistyBerryAiAudioTranscriptionRequest))]
[JsonSerializable(typeof(MistyBerryAiAudioTranscriptionResponse))]
public sealed partial class KernelJsonContext;
