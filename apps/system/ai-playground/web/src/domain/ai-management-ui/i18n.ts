import { createTranslator } from "@mistyberry/desktop-sdk";
import type { AiTestKind } from "./definitions/testTypes";
import type { TranslationLanguage } from "./definitions/translation";

export const t = createTranslator({
  navRouting: { "zh-CN": "路由试验", "en-US": "Test routing" },
  routingUnavailable: { "zh-CN": "当前桌面无法打开路由功能。", "en-US": "Routing is unavailable on this desktop." },
  "app.name": {
    "zh-CN": "AI 测试",
    "en-US": "AI Playground",
  },
  "app.navAriaLabel": {
    "zh-CN": "AI 测试类型导航",
    "en-US": "AI test capability navigation",
  },
  "app.workspaceAria": {
    "zh-CN": "{name}工作区",
    "en-US": "{name} workspace",
  },
  "app.notIntegrated": {
    "zh-CN": "未接入",
    "en-US": "N/A",
  },
  "app.loadingCatalog": {
    "zh-CN": "正在加载模型目录…",
    "en-US": "Loading model catalog…",
  },
  "app.initFailed": {
    "zh-CN": "初始化 AI 测试工作台失败",
    "en-US": "Failed to initialize AI Playground",
  },
  "app.loadModelsFailed": {
    "zh-CN": "加载模型目录失败",
    "en-US": "Failed to load model catalog",
  },
  "app.statusConnected": {
    "zh-CN": "服务已连接",
    "en-US": "Service connected",
  },
  "app.statusReadOnly": {
    "zh-CN": "仅可浏览",
    "en-US": "Read-only",
  },
  "app.statusConnecting": {
    "zh-CN": "连接中…",
    "en-US": "Connecting…",
  },
  "app.autoModelPrefix": {
    "zh-CN": "自动 · {id}",
    "en-US": "Auto · {id}",
  },
  "app.inspectorAria": {
    "zh-CN": "测试检查器",
    "en-US": "Test inspector",
  },
  "app.tabConfiguration": {
    "zh-CN": "测试配置",
    "en-US": "Configuration",
  },
  "app.tabHistory": {
    "zh-CN": "会话历史",
    "en-US": "History",
  },
  "app.refreshModels": {
    "zh-CN": "刷新模型目录",
    "en-US": "Refresh model catalog",
  },
  "app.refreshHistory": {
    "zh-CN": "刷新会话历史",
    "en-US": "Refresh conversation history",
  },

  "api.operationFailed": {
    "zh-CN": "操作未完成，请稍后重试",
    "en-US": "Operation failed. Please try again later.",
  },
  "api.conflictRetained": {
    "zh-CN": "{message}（当前草稿已保留）",
    "en-US": "{message} (current draft retained)",
  },
  "api.unsafeTotal": {
    "zh-CN": "记录总数超出浏览器安全分页范围",
    "en-US": "Total record count exceeds browser safe pagination range",
  },

  "kind.text.label": {
    "zh-CN": "文字 AI 测试",
    "en-US": "Text AI Test",
  },
  "kind.text.short": {
    "zh-CN": "文字",
    "en-US": "Text",
  },
  "kind.text.description": {
    "zh-CN": "验证文字生成、思考推理与流式响应",
    "en-US": "Verify text generation, reasoning, and streaming responses",
  },
  "kind.vision.label": {
    "zh-CN": "图片识别 AI 测试",
    "en-US": "Vision AI Test",
  },
  "kind.vision.short": {
    "zh-CN": "图片识别",
    "en-US": "Vision",
  },
  "kind.vision.description": {
    "zh-CN": "通过图片 URL 或本地图片验证视觉理解",
    "en-US": "Verify visual understanding via image URL or local image upload",
  },
  "kind.translation.label": {
    "zh-CN": "翻译 AI 测试",
    "en-US": "Translation AI Test",
  },
  "kind.translation.short": {
    "zh-CN": "翻译",
    "en-US": "Translation",
  },
  "kind.translation.description": {
    "zh-CN": "按指定源语言与目标语言翻译单段文本",
    "en-US": "Translate a single text passage between source and target languages",
  },
  "kind.embedding.label": {
    "zh-CN": "向量 AI 测试",
    "en-US": "Embedding AI Test",
  },
  "kind.embedding.short": {
    "zh-CN": "向量",
    "en-US": "Embedding",
  },
  "kind.embedding.description": {
    "zh-CN": "生成文本或图片向量并查看维度与成本",
    "en-US": "Generate text or image embeddings and inspect dimensions and cost",
  },
  "kind.image-generation.label": {
    "zh-CN": "图片生成 AI 测试",
    "en-US": "Image Generation AI Test",
  },
  "kind.image-generation.short": {
    "zh-CN": "图片生成",
    "en-US": "Image Gen",
  },
  "kind.image-generation.description": {
    "zh-CN": "按提示词与尺寸生成图片并查看异步任务结果",
    "en-US": "Generate images from prompts and size presets via async tasks",
  },
  "kind.video-generation.label": {
    "zh-CN": "视频生成 AI 测试",
    "en-US": "Video Generation AI Test",
  },
  "kind.video-generation.short": {
    "zh-CN": "视频生成",
    "en-US": "Video Gen",
  },
  "kind.video-generation.description": {
    "zh-CN": "按提示词、清晰度与时长异步生成视频",
    "en-US": "Asynchronously generate videos with prompt, resolution, and duration",
  },
  "kind.3d-generation.label": {
    "zh-CN": "3D 生成 AI 测试",
    "en-US": "3D Generation AI Test",
  },
  "kind.3d-generation.short": {
    "zh-CN": "3D 生成",
    "en-US": "3D Gen",
  },
  "kind.3d-generation.description": {
    "zh-CN": "通过输入图片异步生成 3D 模型",
    "en-US": "Asynchronously generate 3D models from an input image",
  },

  "permission.mediaRequired": {
    "zh-CN": "当前账号需要媒体测试的创建与查看权限",
    "en-US": "Your account requires create and read permissions for media tests",
  },
  "permission.mediaReadRequired": {
    "zh-CN": "当前账号没有查看媒体测试任务的权限",
    "en-US": "Your account does not have permission to view media test tasks",
  },
  "permission.embeddingRequired": {
    "zh-CN": "当前账号没有执行向量测试的权限",
    "en-US": "Your account does not have permission to run embedding tests",
  },
  "permission.chatRequired": {
    "zh-CN": "当前账号没有执行 AI 测试的权限",
    "en-US": "Your account does not have permission to run AI tests",
  },

  "run.failed": {
    "zh-CN": "执行 AI 测试失败",
    "en-US": "AI test execution failed",
  },
  "run.streamFailed": {
    "zh-CN": "流式响应处理失败",
    "en-US": "Failed to process streaming response",
  },
  "run.streamInterrupted": {
    "zh-CN": "流式生成中断",
    "en-US": "Streaming generation interrupted",
  },
  "run.streamInvalidJson": {
    "zh-CN": "流式响应包含无法解析的数据",
    "en-US": "Streaming response contains unparseable data",
  },
  "run.streamInvalidShape": {
    "zh-CN": "流式响应格式无效",
    "en-US": "Invalid streaming response format",
  },
  "run.streamTokenNonNegative": {
    "zh-CN": "流式响应中的 Token 用量必须是非负整数",
    "en-US": "Token usage in streaming response must be a non-negative integer",
  },
  "run.streamTokenSafeRange": {
    "zh-CN": "流式响应中的 Token 用量超出浏览器安全整数范围",
    "en-US": "Token usage in streaming response exceeds browser safe integer range",
  },
  "run.mediaUnknown": {
    "zh-CN": "媒体任务状态未知，已停止跟踪且不会自动重放",
    "en-US": "Media task status is unknown; tracking stopped without automatic replay",
  },
  "run.mediaFailed": {
    "zh-CN": "媒体生成失败",
    "en-US": "Media generation failed",
  },
  "run.mediaDetached": {
    "zh-CN": "已停止在当前页面跟踪，远端任务仍继续执行且不会自动重放",
    "en-US": "Stopped tracking on this page; remote task continues without automatic replay",
  },
  "run.mediaPollFailed": {
    "zh-CN": "轮询媒体任务状态失败",
    "en-US": "Failed to poll media task status",
  },

  "status.cancelled": {
    "zh-CN": "已取消",
    "en-US": "Cancelled",
  },
  "status.failed": {
    "zh-CN": "失败",
    "en-US": "Failed",
  },
  "status.pending": {
    "zh-CN": "排队中",
    "en-US": "Pending",
  },
  "status.processing": {
    "zh-CN": "执行中",
    "en-US": "Processing",
  },
  "status.succeeded": {
    "zh-CN": "已完成",
    "en-US": "Succeeded",
  },

  "issue.kindUnavailable": {
    "zh-CN": "当前测试类型尚未接入",
    "en-US": "This test capability is not yet integrated",
  },
  "issue.noEnabledModel": {
    "zh-CN": "当前没有满足所选能力与响应方式的启用模型",
    "en-US": "No enabled models match the selected capability and response mode",
  },
  "issue.selectedModelUnavailable": {
    "zh-CN": "所选模型不可用或不满足当前所需能力",
    "en-US": "The selected model is unavailable or does not support required capabilities",
  },
  "issue.enterTestContent": {
    "zh-CN": "请输入测试内容",
    "en-US": "Please enter test content",
  },
  "issue.testContentTooLong": {
    "zh-CN": "测试内容不能超过 1000000 个字符",
    "en-US": "Test content cannot exceed 1,000,000 characters",
  },
  "issue.systemPromptTooLong": {
    "zh-CN": "系统提示不能超过 1000000 个字符",
    "en-US": "System prompt cannot exceed 1,000,000 characters",
  },
  "issue.tooManyContextMessages": {
    "zh-CN": "当前上下文超过 200 条消息，请新建会话后继续",
    "en-US": "Context exceeds 200 messages. Start a new conversation to continue.",
  },
  "issue.imageContextOversized": {
    "zh-CN": "图片上下文超过请求大小上限，请新建会话或减少图片",
    "en-US": "Image context exceeds request size limit. Start a new conversation or remove images.",
  },
  "issue.textContextOversized": {
    "zh-CN": "对话上下文超过请求大小上限，请新建会话或减少内容",
    "en-US":
      "Conversation context exceeds request size limit. Start a new conversation or shorten content.",
  },
  "issue.maxOutputTokensRange": {
    "zh-CN": "最大输出 Tokens 须为 1 到 1000000 的整数",
    "en-US": "Max output tokens must be an integer between 1 and 1,000,000",
  },
  "issue.chooseSupportedImage": {
    "zh-CN": "请选择 PNG、JPG 或 WebP 图片",
    "en-US": "Please select a PNG, JPG, or WebP image",
  },
  "issue.onlySupportedImageTypes": {
    "zh-CN": "仅支持 PNG、JPG 或 WebP 图片",
    "en-US": "Only PNG, JPG, or WebP images are supported",
  },
  "issue.emptyImageFile": {
    "zh-CN": "图片文件为空",
    "en-US": "Image file is empty",
  },
  "issue.imageExceedsMaxBytes": {
    "zh-CN": "图片不能超过 1.5 MB",
    "en-US": "Image size cannot exceed 1.5 MB",
  },
  "issue.enterImageHttpsUrl": {
    "zh-CN": "请输入图片 HTTPS URL",
    "en-US": "Please enter an image HTTPS URL",
  },
  "issue.imageUrlTooLong": {
    "zh-CN": "图片 HTTPS URL 不能超过 10000 个字符",
    "en-US": "Image HTTPS URL cannot exceed 10,000 characters",
  },
  "issue.imageUrlPublicHttps": {
    "zh-CN": "图片须使用不含凭据、片段或本地地址的公网 HTTPS URL",
    "en-US": "Image must use a public HTTPS URL without credentials, fragments, or local addresses",
  },
  "issue.invalidImageHttpsUrl": {
    "zh-CN": "请输入有效的图片 HTTPS URL",
    "en-US": "Please enter a valid image HTTPS URL",
  },
  "issue.enterMediaPrompt": {
    "zh-CN": "请输入生成提示词",
    "en-US": "Please enter a generation prompt",
  },
  "issue.mediaPromptTooLong": {
    "zh-CN": "生成提示词不能超过 8000 个字符",
    "en-US": "Generation prompt cannot exceed 8,000 characters",
  },
  "issue.mediaPromptControlChars": {
    "zh-CN": "生成提示词包含不支持的控制字符",
    "en-US": "Generation prompt contains unsupported control characters",
  },
  "issue.invalidImageSize": {
    "zh-CN": "图片尺寸须为 1K、1.5K、2K、3K、4K 或 512–4096 的宽x高",
    "en-US": "Image size must be 1K, 1.5K, 2K, 3K, 4K, or WxH within 512–4096",
  },
  "issue.incompatibleImageSize": {
    "zh-CN": "所选图片尺寸不适用于当前模型顺序，请改用兼容尺寸或指定模型",
    "en-US":
      "Selected image size is incompatible with current model order. Choose a compatible size or specify a model.",
  },
  "issue.invalidVideoResolution": {
    "zh-CN": "视频清晰度无效",
    "en-US": "Invalid video resolution",
  },
  "issue.invalidVideoRatio": {
    "zh-CN": "视频画面比例无效",
    "en-US": "Invalid video aspect ratio",
  },
  "issue.videoDurationRange": {
    "zh-CN": "视频时长须为 {min} 到 {max} 秒的整数",
    "en-US": "Video duration must be an integer between {min} and {max} seconds",
  },
  "issue.videoSeedRange": {
    "zh-CN": "随机种子须为 -1 到 2147483647 的整数，或留空使用供应商默认值",
    "en-US":
      "Seed must be an integer between -1 and 2147483647, or left empty for provider default",
  },
  "issue.enter3dImageUrl": {
    "zh-CN": "请输入 3D 生成的图片 HTTPS URL",
    "en-US": "Please enter an HTTPS image URL for 3D generation",
  },
  "issue.3dImageUrlTooLong": {
    "zh-CN": "3D 输入图片 URL 不能超过 2048 个字符",
    "en-US": "3D input image URL cannot exceed 2,048 characters",
  },
  "issue.3dImageUrlCleanHttps": {
    "zh-CN": "3D 输入图片须为不含凭据或片段的绝对 HTTPS URL",
    "en-US": "3D input image must be an absolute HTTPS URL without credentials or fragments",
  },
  "issue.invalid3dImageUrl": {
    "zh-CN": "请输入有效的 3D 输入图片 HTTPS URL",
    "en-US": "Please enter a valid 3D input image HTTPS URL",
  },
  "issue.unsupportedMediaKind": {
    "zh-CN": "该任务不是当前页面支持的媒体测试类型",
    "en-US": "This task is not a supported media test type",
  },
  "issue.enterEmbeddingText": {
    "zh-CN": "请输入要转换为向量的文本",
    "en-US": "Please enter text to convert to an embedding",
  },
  "issue.chooseEmbeddingImage": {
    "zh-CN": "请选择要转换为向量的 PNG、JPG 或 WebP 图片",
    "en-US": "Please select a PNG, JPG, or WebP image for embedding",
  },
  "issue.embeddingOversized": {
    "zh-CN": "向量请求超过 2 MiB 上限，请缩短文本、指令或更换较小图片",
    "en-US":
      "Embedding request exceeds 2 MiB limit. Shorten text/instructions or use a smaller image.",
  },
  "issue.enterTranslationText": {
    "zh-CN": "请输入要翻译的文本",
    "en-US": "Please enter text to translate",
  },
  "issue.translationTextTooLong": {
    "zh-CN": "待翻译文本不能超过 4000 个字符",
    "en-US": "Text to translate cannot exceed 4,000 characters",
  },
  "issue.chooseTargetLanguage": {
    "zh-CN": "请选择目标语言",
    "en-US": "Please select a target language",
  },
  "issue.invalidSourceLanguage": {
    "zh-CN": "请选择有效的源语言或使用自动识别",
    "en-US": "Please select a valid source language or use auto-detect",
  },
  "issue.translationMaxTokensRange": {
    "zh-CN": "翻译最大输出 Tokens 须为 1 到 3000 的整数",
    "en-US": "Translation max output tokens must be an integer between 1 and 3,000",
  },

  "upload.signatureMismatch": {
    "zh-CN": "图片内容与文件格式不一致",
    "en-US": "Image file signature does not match its declared format",
  },
  "upload.readFailed": {
    "zh-CN": "图片读取失败，请重新选择",
    "en-US": "Failed to read image. Please select again.",
  },
  "upload.decodeFailed": {
    "zh-CN": "图片无法解析，请检查文件是否完整",
    "en-US": "Unable to decode image. Please check if the file is intact.",
  },
  "upload.invalidDimensions": {
    "zh-CN": "图片尺寸无效",
    "en-US": "Invalid image dimensions",
  },

  "chat.ariaLabel": {
    "zh-CN": "聊天测试",
    "en-US": "Chat test workspace",
  },
  "chat.restoreMedia": {
    "zh-CN": "恢复已有任务",
    "en-US": "Restore task",
  },
  "chat.newChat": {
    "zh-CN": "新会话",
    "en-US": "New chat",
  },
  "chat.collapseInspector": {
    "zh-CN": "收起参数与历史栏",
    "en-US": "Collapse inspector pane",
  },
  "chat.expandInspector": {
    "zh-CN": "展开参数与历史栏",
    "en-US": "Expand inspector pane",
  },
  "chat.emptyTitle": {
    "zh-CN": "选择模型发起真实能力测试",
    "en-US": "Select a model to run a live capability test",
  },
  "chat.emptyMediaDesc": {
    "zh-CN":
      "选择支持当前生成能力的模型并填写参数。页面会跟踪异步任务，展示安全的媒体结果与服务端费用。",
    "en-US":
      "Select a model with the required generation capability and configure parameters. Async tasks, safe media previews, and server costs are tracked automatically.",
  },
  "chat.emptyEmbeddingDesc": {
    "zh-CN":
      "选择文本或图片输入并生成真实向量。页面只预览少量坐标，同时显示实际维度、用量与服务端费用。",
    "en-US":
      "Choose text or image input to generate live embeddings. Preview leading coordinates alongside dimensions, token usage, and server cost.",
  },
  "chat.emptyTranslationDesc": {
    "zh-CN": "选择源语言与目标语言翻译当前文本。每次请求独立处理，不携带对话历史。",
    "en-US":
      "Select source and target languages to translate text. Each request runs independently without conversation history.",
  },
  "chat.emptyChatDesc": {
    "zh-CN": "选择可用模型并输入内容。结果会显示实际供应商、上游模型、Token 与响应耗时。",
    "en-US":
      "Select an enabled model and enter a prompt. Results display the provider, upstream model, token usage, and latency.",
  },
  "chat.you": {
    "zh-CN": "你",
    "en-US": "You",
  },
  "chat.default3dPrompt": {
    "zh-CN": "根据输入图片生成 3D 模型",
    "en-US": "Generate 3D model from input image",
  },
  "chat.defaultEmbeddingImagePrompt": {
    "zh-CN": "将所选图片转换为向量",
    "en-US": "Convert selected image to embedding",
  },
  "chat.turnImageAlt": {
    "zh-CN": "本轮识别图片",
    "en-US": "Attached turn image",
  },
  "chat.autoModel": {
    "zh-CN": "自动模型",
    "en-US": "Auto model",
  },
  "chat.phaseDetached": {
    "zh-CN": "已停止跟踪",
    "en-US": "Detached",
  },
  "chat.phaseUnknown": {
    "zh-CN": "状态未知",
    "en-US": "Unknown",
  },
  "chat.phaseSubmitted": {
    "zh-CN": "已提交",
    "en-US": "Submitted",
  },
  "chat.phaseGenerating": {
    "zh-CN": "生成中",
    "en-US": "Generating",
  },
  "chat.phaseThinking": {
    "zh-CN": "正在思考",
    "en-US": "Thinking",
  },
  "chat.phaseResponding": {
    "zh-CN": "正在回答",
    "en-US": "Responding",
  },
  "chat.phaseInterrupted": {
    "zh-CN": "中断",
    "en-US": "Interrupted",
  },
  "chat.phaseCompleted": {
    "zh-CN": "完成",
    "en-US": "Completed",
  },
  "chat.embeddingGenerating": {
    "zh-CN": "正在生成向量，请稍候",
    "en-US": "Generating embedding, please wait…",
  },
  "chat.embeddingDimensions": {
    "zh-CN": "{dimensions} 维向量",
    "en-US": "{dimensions}-D embedding",
  },
  "chat.embeddingGroupCount": {
    "zh-CN": "{count} 组结果",
    "en-US": "{count} result(s)",
  },
  "chat.embeddingResultIndex": {
    "zh-CN": "结果 {index}",
    "en-US": "Result {index}",
  },
  "chat.embeddingPreviewHint": {
    "zh-CN": "仅预览前 12 维，共 {total} 维",
    "en-US": "Previewing first 12 of {total} dimensions",
  },
  "chat.embeddingSparseCount": {
    "zh-CN": "稀疏项 {count}",
    "en-US": "Sparse entries: {count}",
  },
  "chat.embeddingMultiVectorCount": {
    "zh-CN": "多向量 {count} 组",
    "en-US": "Multi-vector groups: {count}",
  },
  "chat.metaInput": {
    "zh-CN": "输入",
    "en-US": "Input",
  },
  "chat.metaOutput": {
    "zh-CN": "输出",
    "en-US": "Output",
  },
  "chat.metaTotal": {
    "zh-CN": "总计",
    "en-US": "Total",
  },
  "chat.metaText": {
    "zh-CN": "文本",
    "en-US": "Text",
  },
  "chat.metaImage": {
    "zh-CN": "图片",
    "en-US": "Image",
  },
  "chat.metaVideo": {
    "zh-CN": "视频",
    "en-US": "Video",
  },
  "chat.metaServerCost": {
    "zh-CN": "服务端费用",
    "en-US": "Server cost",
  },
  "chat.metaDuration": {
    "zh-CN": "耗时",
    "en-US": "Latency",
  },
  "chat.metaFirstToken": {
    "zh-CN": "首 Token",
    "en-US": "TTFT",
  },
  "chat.metaCallDetails": {
    "zh-CN": "调用详情",
    "en-US": "Call details",
  },
  "chat.metaCacheHit": {
    "zh-CN": "缓存命中",
    "en-US": "Cache hit",
  },
  "chat.metaCacheMiss": {
    "zh-CN": "缓存未命中",
    "en-US": "Cache miss",
  },
  "chat.metaEvents": {
    "zh-CN": "事件",
    "en-US": "Events",
  },
  "chat.metaFinishReason": {
    "zh-CN": "结束原因",
    "en-US": "Finish reason",
  },
  "chat.metaRequestId": {
    "zh-CN": "请求 ID",
    "en-US": "Request ID",
  },
  "chat.tokensValue": {
    "zh-CN": "{count} Tokens",
    "en-US": "{count} Tokens",
  },
  "chat.imagesValue": {
    "zh-CN": "{count} 张",
    "en-US": "{count} image(s)",
  },
  "chat.videoSecondsValue": {
    "zh-CN": "{count} 秒",
    "en-US": "{count} s",
  },
  "chat.costNoPermission": {
    "zh-CN": "无费用查看权限",
    "en-US": "No cost permission",
  },
  "chat.costUnknown": {
    "zh-CN": "费用未知",
    "en-US": "Unknown",
  },
  "chat.unitRequests": {
    "zh-CN": "按次",
    "en-US": "Per request",
  },
  "chat.unitOutputTokens": {
    "zh-CN": "输出 Tokens",
    "en-US": "Output tokens",
  },
  "chat.open3dResult": {
    "zh-CN": "在新窗口查看 3D 结果",
    "en-US": "Open 3D result in new window",
  },
  "chat.mediaAwaiting": {
    "zh-CN": "媒体正在生成，页面会自动更新任务状态",
    "en-US": "Generating media; task status updates automatically…",
  },
  "chat.mediaNoOutputPermission": {
    "zh-CN": "任务已完成，当前账号没有查看生成结果的权限",
    "en-US": "Task completed, but your account lacks permission to view outputs",
  },
  "chat.mediaUnsafeUrl": {
    "zh-CN": "服务端返回的媒体地址不可安全展示",
    "en-US": "Media URL returned by server cannot be safely displayed",
  },
  "chat.taskIdLabel": {
    "zh-CN": "任务 ID",
    "en-US": "Task ID",
  },
  "chat.copyTaskId": {
    "zh-CN": "复制任务 ID",
    "en-US": "Copy task ID",
  },
  "chat.taskIdCopied": {
    "zh-CN": "任务 ID 已复制",
    "en-US": "Task ID copied",
  },
  "chat.copyTaskIdFailed": {
    "zh-CN": "无法访问剪贴板，请手动复制任务 ID",
    "en-US": "Clipboard unavailable. Please copy the task ID manually.",
  },
  "chat.billingDetails": {
    "zh-CN": "计费详情",
    "en-US": "Billing details",
  },
  "chat.unitPrice": {
    "zh-CN": "历史单价",
    "en-US": "Unit price",
  },
  "chat.unitQuantity": {
    "zh-CN": "计价数量",
    "en-US": "Billed quantity",
  },
  "chat.billingUnit": {
    "zh-CN": "计价单位",
    "en-US": "Billing unit",
  },
  "chat.reasoningTitle": {
    "zh-CN": "思考过程",
    "en-US": "Reasoning",
  },
  "chat.waitingThinking": {
    "zh-CN": "正在整理思路…",
    "en-US": "Organizing thoughts…",
  },
  "chat.waitingText": {
    "zh-CN": "正在等待模型返回文本…",
    "en-US": "Waiting for model response…",
  },
  "chat.emptyAnswer": {
    "zh-CN": "请求已完成，但没有返回文本",
    "en-US": "Request completed with no text returned",
  },
  "chat.emptyAnswerLengthHint": {
    "zh-CN": "输出可能达到上限，可适当增大最大输出 Tokens 后重新发送",
    "en-US": "Output limit may have been reached. Increase max output tokens and retry.",
  },
  "chat.cancelledNote": {
    "zh-CN": "生成已停止，本轮不会加入后续上下文",
    "en-US": "Generation stopped; this turn is excluded from follow-up context",
  },
  "chat.pendingImageAlt": {
    "zh-CN": "待识别图片预览",
    "en-US": "Pending image preview",
  },
  "chat.removePendingImage": {
    "zh-CN": "移除待识别图片",
    "en-US": "Remove pending image",
  },
  "chat.placeholder3d": {
    "zh-CN": "可选，补充希望生成的 3D 效果…",
    "en-US": "Optional: describe desired 3D style or details…",
  },
  "chat.placeholderMedia": {
    "zh-CN": "描述希望生成的画面、主体、风格与镜头…",
    "en-US": "Describe the scene, subject, style, and camera movement…",
  },
  "chat.placeholderEmbeddingImage": {
    "zh-CN": "图片已在右侧选择，可直接生成向量",
    "en-US": "Image selected in inspector; ready to generate embedding",
  },
  "chat.placeholderEmbeddingText": {
    "zh-CN": "输入要转换为向量的文本…",
    "en-US": "Enter text to convert into an embedding…",
  },
  "chat.placeholderTranslation": {
    "zh-CN": "输入要翻译的文本…",
    "en-US": "Enter text to translate…",
  },
  "chat.placeholderVision": {
    "zh-CN": "输入关于当前图片的问题…",
    "en-US": "Ask a question about the current image…",
  },
  "chat.placeholderChat": {
    "zh-CN": "输入要测试的内容…",
    "en-US": "Enter prompt to test…",
  },
  "chat.inputAriaTranslation": {
    "zh-CN": "待翻译文本",
    "en-US": "Text to translate",
  },
  "chat.inputAriaDefault": {
    "zh-CN": "测试内容",
    "en-US": "Test prompt",
  },
  "chat.uploadImageAria": {
    "zh-CN": "上传图片进行识别",
    "en-US": "Upload image for vision analysis",
  },
  "chat.stopGeneration": {
    "zh-CN": "停止生成",
    "en-US": "Stop",
  },
  "chat.btnRunningMedia": {
    "zh-CN": "生成中",
    "en-US": "Generating",
  },
  "chat.btnRunningEmbedding": {
    "zh-CN": "生成向量中",
    "en-US": "Embedding…",
  },
  "chat.btnRunningTranslation": {
    "zh-CN": "翻译中",
    "en-US": "Translating…",
  },
  "chat.btnRunningChat": {
    "zh-CN": "等待响应",
    "en-US": "Waiting…",
  },
  "chat.btnSubmitMedia": {
    "zh-CN": "开始生成",
    "en-US": "Generate",
  },
  "chat.btnSubmitEmbedding": {
    "zh-CN": "生成向量",
    "en-US": "Embed",
  },
  "chat.btnSubmitTranslation": {
    "zh-CN": "开始翻译",
    "en-US": "Translate",
  },
  "chat.btnSubmitChat": {
    "zh-CN": "发送",
    "en-US": "Send",
  },
  "chat.shortcutGenerate": {
    "zh-CN": "Enter 生成 · Shift + Enter 换行",
    "en-US": "Enter to generate · Shift + Enter for new line",
  },
  "chat.shortcutTranslate": {
    "zh-CN": "Enter 翻译 · Shift + Enter 换行",
    "en-US": "Enter to translate · Shift + Enter for new line",
  },
  "chat.shortcutSend": {
    "zh-CN": "Enter 发送 · Shift + Enter 换行",
    "en-US": "Enter to send · Shift + Enter for new line",
  },
  "chat.visionContextHint": {
    "zh-CN": "图片随本轮消息进入上下文",
    "en-US": "Image is included in conversation context with this turn",
  },

  "config.ariaLabel": {
    "zh-CN": "测试配置",
    "en-US": "Test configuration",
  },
  "config.unavailable": {
    "zh-CN": "测试配置不可用",
    "en-US": "Test configuration is invalid",
  },
  "config.sectionModel": {
    "zh-CN": "模型选择",
    "en-US": "Model Selection",
  },
  "config.testModel": {
    "zh-CN": "测试模型",
    "en-US": "Model",
  },
  "config.autoFirstAvailable": {
    "zh-CN": "自动（首选可用模型）",
    "en-US": "Auto (first available model)",
  },
  "config.matchingModelCount": {
    "zh-CN": "共 {count} 个启用模型满足当前能力",
    "en-US": "{count} enabled model(s) match current capability",
  },
  "config.noMatchingModelsTitle": {
    "zh-CN": "暂无可用模型",
    "en-US": "No matching models",
  },
  "config.sectionGeneration": {
    "zh-CN": "生成方式",
    "en-US": "Generation Mode",
  },
  "config.enableThinking": {
    "zh-CN": "启用思考",
    "en-US": "Enable thinking",
  },
  "config.thinkingSeparateHint": {
    "zh-CN": "思考过程与最终回答分开显示",
    "en-US": "Display reasoning separately from final answer",
  },
  "config.thinkingUnsupportedHint": {
    "zh-CN": "当前可选模型不支持思考能力",
    "en-US": "Current candidate models do not support thinking",
  },
  "config.sseStream": {
    "zh-CN": "SSE 流式响应",
    "en-US": "SSE streaming",
  },
  "config.sseStreamOnHint": {
    "zh-CN": "逐步接收结果，可停止生成",
    "en-US": "Receive incremental tokens with stop control",
  },
  "config.sseStreamOffHint": {
    "zh-CN": "使用普通 HTTPS 等待完整结果",
    "en-US": "Wait for complete response over standard request",
  },
  "config.maxOutputTokens": {
    "zh-CN": "最大输出 Tokens",
    "en-US": "Max output tokens",
  },
  "config.maxOutputTokensHint": {
    "zh-CN": "包含思考与回答的 Token，范围 1–1000000，上游实际限额可能更低",
    "en-US": "Includes reasoning and answer tokens (1–1,000,000; upstream cap may be lower)",
  },
  "config.sectionTranslation": {
    "zh-CN": "翻译参数",
    "en-US": "Translation Parameters",
  },
  "config.sourceLanguage": {
    "zh-CN": "源语言",
    "en-US": "Source language",
  },
  "config.autoDetect": {
    "zh-CN": "自动识别",
    "en-US": "Auto-detect",
  },
  "config.targetLanguage": {
    "zh-CN": "目标语言",
    "en-US": "Target language",
  },
  "config.chooseTargetLanguagePlaceholder": {
    "zh-CN": "选择目标语言",
    "en-US": "Select target language",
  },
  "config.translationMaxTokensHint": {
    "zh-CN": "范围 1–3000，上游实际限额可能更低",
    "en-US": "Range 1–3,000; upstream limit may be lower",
  },
  "config.translationHelp": {
    "zh-CN": "每次只翻译当前输入，不携带系统提示或历史上下文。",
    "en-US": "Translates only the current input without system prompt or conversation history.",
  },
  "config.sectionMedia": {
    "zh-CN": "生成参数",
    "en-US": "Generation Parameters",
  },
  "config.imageSize": {
    "zh-CN": "图片尺寸",
    "en-US": "Image size",
  },
  "config.imageSizePlaceholderOpenAi": {
    "zh-CN": "例如 1024x1024",
    "en-US": "e.g. 1024x1024",
  },
  "config.imageSizePlaceholderDefault": {
    "zh-CN": "例如 2K 或 1024x1024",
    "en-US": "e.g. 2K or 1024x1024",
  },
  "config.imageSizeOpenAiHint": {
    "zh-CN": "支持 1024x1024（正方形）、1536x1024（横版）、1024x1536（竖版），默认输出无水印 PNG",
    "en-US":
      "Supports 1024x1024 (square), 1536x1024 (landscape), 1024x1536 (portrait); outputs watermark-free PNG",
  },
  "config.imageSizeDefaultHint": {
    "zh-CN": "兼容 {presets}；也可输入 512–4096 的宽x高",
    "en-US": "Supports {presets}, or custom WxH within 512–4096",
  },
  "config.watermark": {
    "zh-CN": "水印",
    "en-US": "Watermark",
  },
  "config.watermarkOn": {
    "zh-CN": "添加水印",
    "en-US": "Add watermark",
  },
  "config.watermarkOff": {
    "zh-CN": "不添加水印",
    "en-US": "No watermark",
  },
  "config.providerDefault": {
    "zh-CN": "供应商默认",
    "en-US": "Provider default",
  },
  "config.videoResolution": {
    "zh-CN": "视频清晰度",
    "en-US": "Resolution",
  },
  "config.videoRatio": {
    "zh-CN": "画面比例",
    "en-US": "Aspect ratio",
  },
  "config.ratioAdaptive": {
    "zh-CN": "自适应",
    "en-US": "Adaptive",
  },
  "config.videoDuration": {
    "zh-CN": "视频时长（秒）",
    "en-US": "Duration (seconds)",
  },
  "config.videoDurationKnownHint": {
    "zh-CN": "当前模型支持 {min}–{max} 秒",
    "en-US": "Current model supports {min}–{max} seconds",
  },
  "config.videoDurationUnknownHint": {
    "zh-CN": "具体时长范围请以所选模型的要求为准",
    "en-US": "Refer to the selected model specifications for supported duration range",
  },
  "config.randomSeed": {
    "zh-CN": "随机种子",
    "en-US": "Random seed",
  },
  "config.inputImageHttpsUrl": {
    "zh-CN": "输入图片 HTTPS URL",
    "en-US": "Input image HTTPS URL",
  },
  "config.3dInputHint": {
    "zh-CN": "首版使用固定中等细分与 GLB 格式，只接收可公开访问的 HTTPS 图片",
    "en-US": "Uses medium subdivision and GLB output; requires a publicly accessible HTTPS image",
  },
  "config.mediaAsyncHelp": {
    "zh-CN": "媒体任务提交后异步处理；切换测试类型只停止本页跟踪，不会取消或重复生成。",
    "en-US":
      "Media tasks run asynchronously; switching tabs only detaches local tracking without cancelling or re-running.",
  },
  "config.sectionEmbedding": {
    "zh-CN": "向量输入",
    "en-US": "Embedding Input",
  },
  "config.inputText": {
    "zh-CN": "文本",
    "en-US": "Text",
  },
  "config.inputImage": {
    "zh-CN": "图片",
    "en-US": "Image",
  },
  "config.chooseImageFile": {
    "zh-CN": "选择 PNG、JPG 或 WebP",
    "en-US": "Choose PNG, JPG, or WebP",
  },
  "config.embeddingImageAlt": {
    "zh-CN": "待转换向量的图片预览",
    "en-US": "Embedding image preview",
  },
  "config.removeEmbeddingImage": {
    "zh-CN": "移除向量图片",
    "en-US": "Remove embedding image",
  },
  "config.embeddingImageHint": {
    "zh-CN": "图片在浏览器校验后以 data URL 发送，文件不超过 1.5 MB",
    "en-US": "Validated in browser and sent as data URL (max 1.5 MB)",
  },
  "config.openaiEmbeddingHelp": {
    "zh-CN": "当前模型使用标准 OpenAI /embeddings 文本向量接口，仅发送纯文本并按模型原生维度输出。",
    "en-US":
      "Uses standard OpenAI /embeddings text API; sends plain text and outputs native model dimensions.",
  },
  "config.arkTextEmbeddingHelp": {
    "zh-CN": "当前模型使用方舟文本向量接口，仅发送纯文本；向量维度与高级选项由服务端接口决定。",
    "en-US":
      "Uses Ark text embedding API; sends plain text with server-determined dimensions and options.",
  },
  "config.embeddingDimensions": {
    "zh-CN": "向量维度",
    "en-US": "Dimensions",
  },
  "config.returnSparse": {
    "zh-CN": "返回稀疏向量",
    "en-US": "Return sparse vector",
  },
  "config.returnSparseHint": {
    "zh-CN": "同时返回非零索引与对应值",
    "en-US": "Also return non-zero indices and weights",
  },
  "config.returnMultiVector": {
    "zh-CN": "返回多向量",
    "en-US": "Return multi-vector",
  },
  "config.returnMultiVectorHint": {
    "zh-CN": "由支持该能力的模型返回分段向量",
    "en-US": "Return token/segment vectors when supported by the model",
  },
  "config.embeddingInstructions": {
    "zh-CN": "向量指令",
    "en-US": "Embedding instructions",
  },
  "config.embeddingInstructionsPlaceholder": {
    "zh-CN": "可选，例如：用于中文语义检索",
    "en-US": "Optional, e.g. Retrieve semantically similar passages",
  },
  "config.sectionContext": {
    "zh-CN": "对话上下文",
    "en-US": "Conversation Context",
  },
  "config.carryContext": {
    "zh-CN": "携带上下文",
    "en-US": "Include history",
  },
  "config.contextTurnCount": {
    "zh-CN": "当前 {count} 轮有效对话",
    "en-US": "{count} active turn(s) in context",
  },
  "config.systemPrompt": {
    "zh-CN": "系统提示",
    "en-US": "System prompt",
  },
  "config.systemPromptPlaceholder": {
    "zh-CN": "可选，为模型设定角色和回答要求",
    "en-US": "Optional: define model role and response guidelines",
  },
  "config.systemPromptHint": {
    "zh-CN": "作为请求中的第一条消息发送一次",
    "en-US": "Sent once as the leading system message",
  },
  "config.sectionCurrentImage": {
    "zh-CN": "当前图片",
    "en-US": "Current Image",
  },
  "config.imageSourceUrl": {
    "zh-CN": "HTTPS URL",
    "en-US": "HTTPS URL",
  },
  "config.imageSourceUpload": {
    "zh-CN": "本地上传",
    "en-US": "Local upload",
  },
  "config.imageHttpsUrl": {
    "zh-CN": "图片 HTTPS URL",
    "en-US": "Image HTTPS URL",
  },
  "config.removeImage": {
    "zh-CN": "移除图片",
    "en-US": "Remove image",
  },
  "config.visionUploadHint": {
    "zh-CN": "文件不超过 1.5 MB，并校验真实格式与尺寸",
    "en-US": "Max 1.5 MB; actual file signature and dimensions are verified",
  },
  "config.imageDetail": {
    "zh-CN": "图片精度",
    "en-US": "Image detail",
  },
  "config.detailAuto": {
    "zh-CN": "自动",
    "en-US": "Auto",
  },
  "config.detailLow": {
    "zh-CN": "低精度",
    "en-US": "Low",
  },
  "config.detailHigh": {
    "zh-CN": "高精度",
    "en-US": "High",
  },
  "config.detailHint": {
    "zh-CN": "携带上下文时，后续追问会再次发送本轮图片",
    "en-US": "When history is enabled, follow-up turns retain this image in context",
  },
  "config.reset": {
    "zh-CN": "重置配置",
    "en-US": "Reset configuration",
  },

  "history.ariaLabel": {
    "zh-CN": "会话历史",
    "en-US": "Conversation history",
  },
  "history.help": {
    "zh-CN": "保存在当前账号的本机模块数据中，可通过本地数据功能上传或下载。",
    "en-US": "Saved in your account's local module storage and synced with desktop data.",
  },
  "history.ephemeral": {
    "zh-CN": "当前使用临时内存存储，刷新后历史可能丢失",
    "en-US": "Using temporary in-memory storage; history may be lost on refresh",
  },
  "history.ephemeralWithReason": {
    "zh-CN": "当前使用临时内存存储，刷新后历史可能丢失：{reason}",
    "en-US": "Using temporary in-memory storage; history may be lost on refresh: {reason}",
  },
  "history.loading": {
    "zh-CN": "正在加载会话历史…",
    "en-US": "Loading conversation history…",
  },
  "history.emptyTitle": {
    "zh-CN": "暂无本机会话",
    "en-US": "No conversations yet",
  },
  "history.emptyDesc": {
    "zh-CN": "完成一次测试后会自动保存",
    "en-US": "Completed test sessions are saved automatically",
  },
  "history.deleteAria": {
    "zh-CN": "删除会话：{title}",
    "en-US": "Delete conversation: {title}",
  },
  "history.confirmDelete": {
    "zh-CN": "删除本机会话“{title}”？此操作无法撤销。",
    "en-US": 'Delete local conversation "{title}"? This action cannot be undone.',
  },
  "history.deleted": {
    "zh-CN": "会话已删除",
    "en-US": "Conversation deleted",
  },
  "history.loadFailed": {
    "zh-CN": "加载会话历史失败",
    "en-US": "Failed to load conversation history",
  },
  "history.saveFailedContinue": {
    "zh-CN": "历史保存失败，当前会话可继续：{message}",
    "en-US": "Failed to save history (current session can continue): {message}",
  },
  "history.removeFailed": {
    "zh-CN": "删除会话历史失败",
    "en-US": "Failed to delete conversation history",
  },
  "history.incompleteRecord": {
    "zh-CN": "本机历史记录不完整",
    "en-US": "Local conversation record is incomplete",
  },
  "history.unchunkableChar": {
    "zh-CN": "本机历史记录包含无法分块的字符",
    "en-US": "Local conversation record contains unchunkable characters",
  },
  "history.invalidFormat": {
    "zh-CN": "本机历史记录格式无效",
    "en-US": "Invalid local conversation record format",
  },
  "history.embeddingOmitted": {
    "zh-CN": "向量坐标未写入本机会话历史，需要时请重新执行",
    "en-US": "Embedding vectors are omitted from local history; re-run when needed",
  },
  "history.runningMediaSaved": {
    "zh-CN": "历史已保存，重新打开时会刷新媒体任务状态",
    "en-US": "History saved; media task status refreshes when reopened",
  },
  "history.mediaStillProcessing": {
    "zh-CN": "媒体任务仍在处理中，可使用“恢复已有任务”继续跟踪",
    "en-US": 'Media task is still processing; use "Restore task" to resume tracking',
  },
  "history.waitFinishBeforeSwitch": {
    "zh-CN": "请等待当前测试结束后再切换会话",
    "en-US": "Please wait for the current test to finish before switching conversations",
  },

  "restore.title": {
    "zh-CN": "恢复已有媒体任务",
    "en-US": "Restore Existing Media Task",
  },
  "restore.confirmText": {
    "zh-CN": "加载任务",
    "en-US": "Load Task",
  },
  "restore.busyText": {
    "zh-CN": "加载中…",
    "en-US": "Loading…",
  },
  "restore.fieldLabel": {
    "zh-CN": "媒体任务 ID",
    "en-US": "Media Task ID",
  },
  "restore.placeholder": {
    "zh-CN": "请输入任务 ID（Snowflake ID）",
    "en-US": "Enter task ID (Snowflake ID)",
  },
  "restore.hint": {
    "zh-CN": "只能加载当前账号有权查看的图片、视频或 3D 测试任务",
    "en-US": "Only image, video, or 3D test tasks accessible to your account can be loaded",
  },
  "restore.invalidTaskId": {
    "zh-CN": "请输入有效的媒体任务 ID",
    "en-US": "Please enter a valid media task ID",
  },
  "restore.waitFinish": {
    "zh-CN": "请等待当前测试结束后再恢复任务",
    "en-US": "Please wait for the current test to finish before restoring a task",
  },
  "restore.promptLabel": {
    "zh-CN": "恢复已有媒体任务",
    "en-US": "Restored existing media task",
  },
  "restore.succeeded": {
    "zh-CN": "媒体任务已加载",
    "en-US": "Media task loaded",
  },
  "restore.failed": {
    "zh-CN": "恢复媒体任务失败",
    "en-US": "Failed to restore media task",
  },

  "media.loadingImage": {
    "zh-CN": "正在安全加载图片…",
    "en-US": "Securely loading image…",
  },
  "media.loadingVideo": {
    "zh-CN": "正在安全加载视频…",
    "en-US": "Securely loading video…",
  },
  "media.loadImageFailedTitle": {
    "zh-CN": "图片加载失败",
    "en-US": "Failed to load image",
  },
  "media.loadVideoFailedTitle": {
    "zh-CN": "视频加载失败",
    "en-US": "Failed to load video",
  },
  "media.retryLoad": {
    "zh-CN": "重试加载",
    "en-US": "Retry",
  },
  "media.generatedImageAlt": {
    "zh-CN": "AI 生成图片",
    "en-US": "AI generated image",
  },
  "media.imagePreviewError": {
    "zh-CN": "图片无法预览，可下载后查看或重试加载",
    "en-US": "Unable to preview image. Download to view or retry loading.",
  },
  "media.videoPlaybackError": {
    "zh-CN": "视频无法播放，可下载后查看或重试加载",
    "en-US": "Unable to play video. Download to view or retry loading.",
  },
  "media.downloadImage": {
    "zh-CN": "下载图片",
    "en-US": "Download image",
  },
  "media.downloadVideo": {
    "zh-CN": "下载视频",
    "en-US": "Download video",
  },

  "lang.zh": { "zh-CN": "简体中文", "en-US": "Simplified Chinese" },
  "lang.zh-Hant": { "zh-CN": "繁体中文", "en-US": "Traditional Chinese" },
  "lang.en": { "zh-CN": "英语", "en-US": "English" },
  "lang.ja": { "zh-CN": "日语", "en-US": "Japanese" },
  "lang.ko": { "zh-CN": "韩语", "en-US": "Korean" },
  "lang.de": { "zh-CN": "德语", "en-US": "German" },
  "lang.fr": { "zh-CN": "法语", "en-US": "French" },
  "lang.es": { "zh-CN": "西班牙语", "en-US": "Spanish" },
  "lang.it": { "zh-CN": "意大利语", "en-US": "Italian" },
  "lang.pt": { "zh-CN": "葡萄牙语", "en-US": "Portuguese" },
  "lang.ru": { "zh-CN": "俄语", "en-US": "Russian" },
  "lang.th": { "zh-CN": "泰语", "en-US": "Thai" },
  "lang.vi": { "zh-CN": "越南语", "en-US": "Vietnamese" },
  "lang.ar": { "zh-CN": "阿拉伯语", "en-US": "Arabic" },
  "lang.cs": { "zh-CN": "捷克语", "en-US": "Czech" },
  "lang.da": { "zh-CN": "丹麦语", "en-US": "Danish" },
  "lang.fi": { "zh-CN": "芬兰语", "en-US": "Finnish" },
  "lang.hr": { "zh-CN": "克罗地亚语", "en-US": "Croatian" },
  "lang.hu": { "zh-CN": "匈牙利语", "en-US": "Hungarian" },
  "lang.id": { "zh-CN": "印度尼西亚语", "en-US": "Indonesian" },
  "lang.ms": { "zh-CN": "马来语", "en-US": "Malay" },
  "lang.nb": { "zh-CN": "挪威语", "en-US": "Norwegian" },
  "lang.nl": { "zh-CN": "荷兰语", "en-US": "Dutch" },
  "lang.pl": { "zh-CN": "波兰语", "en-US": "Polish" },
  "lang.ro": { "zh-CN": "罗马尼亚语", "en-US": "Romanian" },
  "lang.sv": { "zh-CN": "瑞典语", "en-US": "Swedish" },
  "lang.tr": { "zh-CN": "土耳其语", "en-US": "Turkish" },
  "lang.uk": { "zh-CN": "乌克兰语", "en-US": "Ukrainian" },
});

export function kindLabel(kind: AiTestKind): string {
  return t(`kind.${kind}.label`);
}

export function kindShortLabel(kind: AiTestKind): string {
  return t(`kind.${kind}.short`);
}

export function kindDescription(kind: AiTestKind): string {
  return t(`kind.${kind}.description`);
}

export function translationLanguageLabel(code: TranslationLanguage): string {
  return `${t(`lang.${code}`)} (${code})`;
}
