using System.Text.Json.Serialization;

namespace MistyBerry.Code.Server;

/// <summary>
/// 描述 MistyBerry Code 识别的单个共享工作区项
/// </summary>
/// <param name="ProjectId">项目标识</param>
/// <param name="ProjectName">项目名称</param>
/// <param name="WorkspaceId">工作区标识</param>
/// <param name="WorkspaceName">工作区名称</param>
/// <param name="RootPath">规范化根目录绝对路径</param>
/// <param name="Branch">当前 Git 分支</param>
/// <param name="IsPrimary">是否为主工作区</param>
public sealed record CodeWorkspaceItemDto(
    string ProjectId,
    string ProjectName,
    string WorkspaceId,
    string WorkspaceName,
    string RootPath,
    string? Branch,
    bool IsPrimary);

/// <summary>
/// 描述 MistyBerry Code 工作区列表响应
/// </summary>
/// <param name="CanWrite">是否允许写入</param>
/// <param name="Items">工作区集合</param>
/// <param name="Total">总条数</param>
public sealed record CodeWorkspaceListDto(
    bool CanWrite,
    CodeWorkspaceItemDto[] Items,
    int Total);

/// <summary>
/// 描述目录探测请求
/// </summary>
/// <param name="RootPath">绝对目录路径</param>
public sealed record CodeInspectRequest(
    string RootPath);

/// <summary>
/// 描述目录探测结果
/// </summary>
/// <param name="RootPath">规范化根目录</param>
/// <param name="Name">目录名</param>
/// <param name="IsGitRepository">是否为 Git 仓库</param>
/// <param name="Branch">当前分支名</param>
/// <param name="CanWrite">是否可写</param>
/// <param name="MatchedProjectId">匹配的项目标识</param>
/// <param name="MatchedWorkspaceId">匹配的工作区标识</param>
public sealed record CodeInspectResultDto(
    string RootPath,
    string Name,
    bool IsGitRepository,
    string? Branch,
    bool CanWrite,
    string? MatchedProjectId,
    string? MatchedWorkspaceId);

/// <summary>
/// 描述文件树中的单个条目
/// </summary>
/// <param name="Name">名称</param>
/// <param name="RelativePath">相对路径</param>
/// <param name="Kind">条目类型 (file 或 directory)</param>
/// <param name="SizeBytes">字节大小</param>
/// <param name="UpdatedAt">更新时间戳文本</param>
/// <param name="GitStatus">Git 状态标记</param>
/// <param name="IsIgnored">是否被忽略</param>
/// <param name="HasChildren">目录是否可能存在子项</param>
public sealed record CodeTreeEntryDto(
    string Name,
    string RelativePath,
    string Kind,
    long SizeBytes,
    string UpdatedAt,
    string? GitStatus,
    bool IsIgnored,
    bool HasChildren);

/// <summary>
/// 描述目录树查询响应
/// </summary>
/// <param name="RootPath">根目录</param>
/// <param name="RelativePath">当前相对目录</param>
/// <param name="Branch">当前分支</param>
/// <param name="Items">条目数组</param>
public sealed record CodeTreeResultDto(
    string RootPath,
    string RelativePath,
    string? Branch,
    CodeTreeEntryDto[] Items);

/// <summary>
/// 描述读取的文本或二进制文件内容
/// </summary>
/// <param name="RootPath">根目录</param>
/// <param name="RelativePath">相对路径</param>
/// <param name="Name">文件名</param>
/// <param name="Language">语言标识</param>
/// <param name="Content">文件文本</param>
/// <param name="Etag">SHA-256 哈希标签</param>
/// <param name="LineEnding">换行风格</param>
/// <param name="SizeBytes">字节长度</param>
/// <param name="IsBinary">是否为二进制</param>
/// <param name="IsTooLarge">是否过大</param>
/// <param name="ReadOnly">是否只读</param>
/// <param name="GitStatus">Git 状态</param>
/// <param name="UpdatedAt">更新时间戳</param>
public sealed record CodeFileDto(
    string RootPath,
    string RelativePath,
    string Name,
    string Language,
    string Content,
    string Etag,
    string LineEnding,
    long SizeBytes,
    bool IsBinary,
    bool IsTooLarge,
    bool ReadOnly,
    string? GitStatus,
    string UpdatedAt);

/// <summary>
/// 描述写入文件请求
/// </summary>
/// <param name="RootPath">根目录</param>
/// <param name="RelativePath">相对路径</param>
/// <param name="Content">文件内容</param>
/// <param name="ExpectedEtag">期望原文件 ETag</param>
/// <param name="LineEnding">换行风格</param>
public sealed record CodeWriteFileRequest(
    string RootPath,
    string RelativePath,
    string Content,
    string? ExpectedEtag = null,
    string? LineEnding = null);

/// <summary>
/// 描述文件写入成功响应
/// </summary>
/// <param name="RelativePath">相对路径</param>
/// <param name="Etag">新 ETag</param>
/// <param name="SizeBytes">字节长度</param>
/// <param name="UpdatedAt">更新时间</param>
public sealed record CodeWriteFileResultDto(
    string RelativePath,
    string Etag,
    long SizeBytes,
    string UpdatedAt);

/// <summary>
/// 描述单文件 Diff 响应
/// </summary>
/// <param name="RelativePath">相对路径</param>
/// <param name="Language">语言标识</param>
/// <param name="HeadExists">HEAD 中是否存在</param>
/// <param name="OriginalContent">原始内容</param>
/// <param name="ModifiedContent">当前内容</param>
/// <param name="Etag">当前 ETag</param>
public sealed record CodeFileDiffDto(
    string RelativePath,
    string Language,
    bool HeadExists,
    string OriginalContent,
    string ModifiedContent,
    string Etag);

/// <summary>
/// 描述新建文件或目录请求
/// </summary>
/// <param name="RootPath">根目录</param>
/// <param name="RelativePath">相对路径</param>
/// <param name="Kind">条目类型</param>
/// <param name="InitialContent">可选初始内容</param>
public sealed record CodeCreateEntryRequest(
    string RootPath,
    string RelativePath,
    string Kind,
    string? InitialContent = null);

/// <summary>
/// 描述重命名请求
/// </summary>
/// <param name="RootPath">根目录</param>
/// <param name="FromRelativePath">源相对路径</param>
/// <param name="ToRelativePath">目标相对路径</param>
public sealed record CodeRenameEntryRequest(
    string RootPath,
    string FromRelativePath,
    string ToRelativePath);

/// <summary>
/// 描述删除条目请求
/// </summary>
/// <param name="RootPath">根目录</param>
/// <param name="RelativePath">相对路径</param>
public sealed record CodeDeleteEntryRequest(
    string RootPath,
    string RelativePath);

/// <summary>
/// 描述创建或重命名结果
/// </summary>
/// <param name="RelativePath">相对路径</param>
/// <param name="Kind">条目类型</param>
public sealed record CodeEntryMutationDto(
    string RelativePath,
    string Kind);

/// <summary>
/// 描述删除结果
/// </summary>
/// <param name="Deleted">是否已删除</param>
/// <param name="RelativePath">相对路径</param>
public sealed record CodeDeleteResultDto(
    bool Deleted,
    string RelativePath);

/// <summary>
/// 描述文件上传请求
/// </summary>
/// <param name="RootPath">目标工作区根目录</param>
/// <param name="RelativeDirectory">目标相对目录</param>
/// <param name="FileName">目标文件名</param>
/// <param name="ContentBase64">文件内容 Base64</param>
/// <param name="Overwrite">是否允许覆盖</param>
public sealed record CodeUploadFileRequest(
    string RootPath,
    string? RelativeDirectory,
    string FileName,
    string ContentBase64,
    bool Overwrite = false);

/// <summary>
/// 描述文件上传结果
/// </summary>
/// <param name="RelativePath">写入相对路径</param>
/// <param name="SizeBytes">写入字节数</param>
/// <param name="UpdatedAt">更新时间戳</param>
public sealed record CodeUploadFileResultDto(
    string RelativePath,
    long SizeBytes,
    string UpdatedAt);

/// <summary>
/// 描述从宿主机复制文件请求
/// </summary>
/// <param name="RootPath">目标工作区根目录</param>
/// <param name="TargetDirectory">目标相对目录</param>
/// <param name="SourceRootPath">源根目录</param>
/// <param name="SourceRelativePaths">源相对路径数组</param>
/// <param name="Overwrite">是否允许覆盖</param>
public sealed record CodeCopyFromHostRequest(
    string RootPath,
    string? TargetDirectory,
    string SourceRootPath,
    string[] SourceRelativePaths,
    bool Overwrite = false);

/// <summary>
/// 描述从宿主机复制文件结果
/// </summary>
/// <param name="CopiedPaths">成功复制的目标相对路径数组</param>
/// <param name="CopiedCount">复制数量</param>
public sealed record CodeCopyFromHostResultDto(
    string[] CopiedPaths,
    int CopiedCount);

/// <summary>
/// 描述删除工作区结果
/// </summary>
/// <param name="Deleted">是否已移除</param>
/// <param name="WorkspaceId">工作区标识</param>
/// <param name="RootPath">根目录路径</param>
public sealed record CodeDeleteWorkspaceResultDto(
    bool Deleted,
    string WorkspaceId,
    string RootPath);

/// <summary>
/// 描述全文搜索请求
/// </summary>
/// <param name="RootPath">根目录</param>
/// <param name="Query">检索词</param>
/// <param name="IsRegex">是否使用正则</param>
/// <param name="CaseSensitive">是否区分大小写</param>
/// <param name="WholeWord">是否全词匹配</param>
/// <param name="MaxResults">最大命中数</param>
public sealed record CodeSearchRequest(
    string RootPath,
    string Query,
    bool IsRegex = false,
    bool CaseSensitive = false,
    bool WholeWord = false,
    int MaxResults = 200);

/// <summary>
/// 描述单行检索命中
/// </summary>
/// <param name="Line">行号</param>
/// <param name="Column">列号</param>
/// <param name="MatchLength">命中长度</param>
/// <param name="LineText">所在行预览</param>
public sealed record CodeSearchLineMatchDto(
    int Line,
    int Column,
    int MatchLength,
    string LineText);

/// <summary>
/// 描述单文件检索命中集合
/// </summary>
/// <param name="RelativePath">相对路径</param>
/// <param name="Language">语言标识</param>
/// <param name="Matches">命中数组</param>
public sealed record CodeSearchFileMatchDto(
    string RelativePath,
    string Language,
    CodeSearchLineMatchDto[] Matches);

/// <summary>
/// 描述全文搜索总响应
/// </summary>
/// <param name="Query">搜索词</param>
/// <param name="FilesMatched">命中文件数</param>
/// <param name="TotalMatches">总命中次数</param>
/// <param name="Truncated">是否截断</param>
/// <param name="DurationMs">耗时毫秒</param>
/// <param name="Files">命中文件列表</param>
public sealed record CodeSearchResultDto(
    string Query,
    int FilesMatched,
    int TotalMatches,
    bool Truncated,
    long DurationMs,
    CodeSearchFileMatchDto[] Files);

/// <summary>
/// 描述批量替换请求
/// </summary>
/// <param name="RootPath">根目录</param>
/// <param name="Query">查找文本</param>
/// <param name="Replacement">替换文本</param>
/// <param name="CaseSensitive">区分大小写</param>
/// <param name="RelativePaths">限定相对路径数组</param>
public sealed record CodeReplaceRequest(
    string RootPath,
    string Query,
    string Replacement,
    bool CaseSensitive = false,
    string[]? RelativePaths = null);

/// <summary>
/// 描述批量替换结果
/// </summary>
/// <param name="FilesModified">修改文件数</param>
/// <param name="ReplacementsCount">替换总次数</param>
/// <param name="ModifiedPaths">修改文件路径数组</param>
public sealed record CodeReplaceResultDto(
    int FilesModified,
    int ReplacementsCount,
    string[] ModifiedPaths);

/// <summary>
/// 描述 Git 单文件状态项
/// </summary>
/// <param name="Path">相对路径</param>
/// <param name="OriginalPath">重命名时的原路径</param>
/// <param name="IndexStatus">暂存区状态码</param>
/// <param name="WorktreeStatus">工作区状态码</param>
/// <param name="Staged">是否已暂存</param>
/// <param name="Unstaged">是否未暂存</param>
/// <param name="Untracked">是否为未跟踪文件</param>
/// <param name="Conflicted">是否存在冲突</param>
public sealed record CodeGitFileStatusDto(
    string Path,
    string? OriginalPath,
    string IndexStatus,
    string WorktreeStatus,
    bool Staged,
    bool Unstaged,
    bool Untracked,
    bool Conflicted);

/// <summary>
/// 描述 Git 仓库状态快照
/// </summary>
/// <param name="WorkspaceId">工作区标识</param>
/// <param name="WorktreePath">工作区路径</param>
/// <param name="IsGitRepository">是否为仓库</param>
/// <param name="BranchName">当前分支名</param>
/// <param name="Branch">当前分支兼容字段</param>
/// <param name="Upstream">上游分支</param>
/// <param name="HeadOid">当前 HEAD 提交哈希</param>
/// <param name="Ahead">领先提交数</param>
/// <param name="Behind">落后提交数</param>
/// <param name="StashCount">储藏数量</param>
/// <param name="IsClean">工作区是否干净</param>
/// <param name="Files">变更文件集合</param>
public sealed record CodeGitStatusDto(
    string? WorkspaceId,
    string? WorktreePath,
    bool IsGitRepository,
    string? BranchName,
    string? Branch,
    string? Upstream,
    string? HeadOid,
    int Ahead,
    int Behind,
    int StashCount,
    bool IsClean,
    CodeGitFileStatusDto[] Files);

/// <summary>
/// 描述 Git 差异输出响应
/// </summary>
/// <param name="WorkspaceId">工作区标识</param>
/// <param name="Path">文件相对路径</param>
/// <param name="Staged">是否为暂存区差异</param>
/// <param name="Diff">统一差异文本</param>
/// <param name="Truncated">是否已截断</param>
public sealed record CodeGitDiffDto(
    string? WorkspaceId,
    string? Path,
    bool Staged,
    string Diff,
    bool Truncated);

/// <summary>
/// 描述 Git 单行归属追踪记录
/// </summary>
/// <param name="Line">从 1 开始的行号</param>
/// <param name="Sha">完整提交哈希</param>
/// <param name="ShortSha">缩写提交哈希</param>
/// <param name="Author">提交作者名称</param>
/// <param name="AuthorTimeUnix">作者提交时间戳 (Unix 秒)</param>
/// <param name="Summary">提交首行摘要</param>
/// <param name="Uncommitted">是否为尚未提交的本地修改</param>
public sealed record CodeGitBlameLineDto(
    int Line,
    string Sha,
    string ShortSha,
    string Author,
    long AuthorTimeUnix,
    string Summary,
    bool Uncommitted);

/// <summary>
/// 描述单文件 Git 逐行归属追踪响应
/// </summary>
/// <param name="Path">规范化相对文件路径</param>
/// <param name="IsTracked">文件是否受 Git 跟踪且存在有效归属数据</param>
/// <param name="Lines">逐行归属明细数组</param>
public sealed record CodeGitBlameResultDto(
    string Path,
    bool IsTracked,
    CodeGitBlameLineDto[] Lines);

/// <summary>
/// 描述单文件在当前 Git HEAD 提交中的原始内容响应
/// </summary>
/// <param name="Path">规范化相对文件路径</param>
/// <param name="IsGitRepository">工作区是否为 Git 仓库</param>
/// <param name="ExistsInHead">文件是否存在于当前 HEAD 提交</param>
/// <param name="Content">HEAD 中的 UTF-8 文本内容</param>
/// <param name="IsTooLarge">文件大小超限或无法安全确定时跳过差异计算</param>
public sealed record CodeGitHeadContentDto(
    string Path,
    bool IsGitRepository,
    bool ExistsInHead,
    string Content,
    bool IsTooLarge = false);

/// <summary>
/// 描述 Git 提交结果
/// </summary>
/// <param name="WorkspaceId">工作区标识</param>
/// <param name="CommitSha">新提交哈希</param>
/// <param name="BranchName">当前分支名</param>
/// <param name="Branch">当前分支兼容字段</param>
/// <param name="Summary">提交摘要</param>
public sealed record CodeGitCommitResultDto(
    string? WorkspaceId,
    string CommitSha,
    string? BranchName,
    string? Branch,
    string? Summary);

/// <summary>
/// 描述单个 Git 分支条目
/// </summary>
/// <param name="Name">分支名</param>
/// <param name="IsCurrent">是否为当前分支</param>
/// <param name="IsRemote">是否为远端分支</param>
/// <param name="Upstream">上游分支名</param>
/// <param name="CommitShortHash">最新提交短哈希</param>
/// <param name="CheckedOutWorkspacePath">签出所在工作区路径</param>
public sealed record CodeGitBranchItemDto(
    string Name,
    bool IsCurrent,
    bool IsRemote,
    string? Upstream,
    string CommitShortHash,
    string? CheckedOutWorkspacePath);

/// <summary>
/// 描述 Git 分支列表响应
/// </summary>
/// <param name="Current">当前分支</param>
/// <param name="Items">分支列表</param>
public sealed record CodeGitBranchListDto(
    string? Current,
    CodeGitBranchItemDto[] Items);

/// <summary>
/// 描述单条 Git 提交日志项
/// </summary>
/// <param name="Hash">完整提交哈希</param>
/// <param name="ShortHash">短提交哈希</param>
/// <param name="Parents">父提交哈希数组</param>
/// <param name="AuthorName">作者名</param>
/// <param name="AuthorEmail">作者邮箱</param>
/// <param name="CommittedAt">提交时间 ISO 文本</param>
/// <param name="Subject">提交标题</param>
/// <param name="Refs">关联引用名数组</param>
public sealed record CodeGitCommitItemDto(
    string Hash,
    string ShortHash,
    string[] Parents,
    string AuthorName,
    string AuthorEmail,
    string CommittedAt,
    string Subject,
    string[] Refs);

/// <summary>
/// 描述 Git 提交日志列表响应
/// </summary>
/// <param name="Branch">当前分支</param>
/// <param name="Upstream">上游分支</param>
/// <param name="Ahead">领先提交数</param>
/// <param name="Behind">落后提交数</param>
/// <param name="Items">提交条目数组</param>
public sealed record CodeGitLogResultDto(
    string? Branch,
    string? Upstream,
    int Ahead,
    int Behind,
    CodeGitCommitItemDto[] Items);

/// <summary>
/// 描述 Git 单次提交详情
/// </summary>
/// <param name="Hash">完整提交哈希</param>
/// <param name="ShortHash">短提交哈希</param>
/// <param name="Parents">父提交哈希数组</param>
/// <param name="AuthorName">作者名</param>
/// <param name="AuthorEmail">作者邮箱</param>
/// <param name="CommittedAt">提交时间 ISO 文本</param>
/// <param name="Subject">提交标题</param>
/// <param name="Body">提交正文</param>
/// <param name="FilesChanged">变更文件数组</param>
/// <param name="Diff">差异文本</param>
/// <param name="Truncated">是否截断</param>
/// <param name="WorkspacePrefix">工作区相对于仓库根目录的路径前缀</param>
public sealed record CodeGitCommitDetailDto(
    string Hash,
    string ShortHash,
    string[] Parents,
    string AuthorName,
    string AuthorEmail,
    string CommittedAt,
    string Subject,
    string Body,
    string[] FilesChanged,
    string Diff,
    bool Truncated,
    string WorkspacePrefix);

/// <summary>
/// 描述 Git 分支对比中的单个变更文件
/// </summary>
/// <param name="Path">相对路径</param>
/// <param name="Status">状态字母</param>
public sealed record CodeGitCompareFileDto(
    string Path,
    string Status);

/// <summary>
/// 描述 Git 分支对比结果
/// </summary>
/// <param name="BaseRef">基准引用</param>
/// <param name="TargetRef">目标引用</param>
/// <param name="CommitsOnlyInBase">仅基准分支含有的提交</param>
/// <param name="CommitsOnlyInTarget">仅目标分支含有的提交</param>
/// <param name="FilesChanged">文件差异清单</param>
/// <param name="Diff">统一差异文本</param>
/// <param name="Truncated">是否截断</param>
public sealed record CodeGitCompareResultDto(
    string BaseRef,
    string TargetRef,
    CodeGitCommitItemDto[] CommitsOnlyInBase,
    CodeGitCommitItemDto[] CommitsOnlyInTarget,
    CodeGitCompareFileDto[] FilesChanged,
    string Diff,
    bool Truncated);

/// <summary>
/// 描述 Git 远程仓库项
/// </summary>
/// <param name="Name">远程名称</param>
/// <param name="FetchUrl">拉取地址</param>
/// <param name="PushUrl">推送地址</param>
public sealed record CodeGitRemoteItemDto(
    string Name,
    string FetchUrl,
    string PushUrl);

/// <summary>
/// 描述 Git 远程仓库列表响应
/// </summary>
/// <param name="Items">远程仓库列表</param>
public sealed record CodeGitRemoteListDto(
    CodeGitRemoteItemDto[] Items);

/// <summary>
/// 描述 Git 远端连通性测试结果
/// </summary>
/// <param name="Ok">是否连通</param>
/// <param name="Remote">远程名</param>
/// <param name="Summary">摘要说明</param>
/// <param name="LatencyMs">耗时毫秒</param>
public sealed record CodeGitConnectionTestResultDto(
    bool Ok,
    string Remote,
    string Summary,
    long LatencyMs);

/// <summary>
/// 描述 Git 同步操作结果 (fetch/pull/push)
/// </summary>
/// <param name="Operation">操作名</param>
/// <param name="Remote">远程名</param>
/// <param name="Summary">结果摘要</param>
/// <param name="Output">原始命令输出</param>
/// <param name="Status">更新后的仓库状态</param>
public sealed record CodeGitSyncResultDto(
    string Operation,
    string? Remote,
    string Summary,
    string Output,
    CodeGitStatusDto Status);

/// <summary>
/// 描述 Git 分支管理操作结果
/// </summary>
/// <param name="Operation">操作名</param>
/// <param name="Summary">结果摘要</param>
/// <param name="Status">更新后的仓库状态</param>
public sealed record CodeGitBranchOperationResultDto(
    string Operation,
    string Summary,
    CodeGitStatusDto Status);

/// <summary>
/// 描述单个 Git Stash 记录
/// </summary>
/// <param name="Ref">储藏引用 (如 stash@{0})</param>
/// <param name="Index">索引号</param>
/// <param name="Branch">所在分支名</param>
/// <param name="Message">说明文本</param>
/// <param name="CreatedAt">创建时间戳</param>
public sealed record CodeGitStashItemDto(
    string Ref,
    int Index,
    string Branch,
    string Message,
    string CreatedAt);

/// <summary>
/// 描述 Git Stash 列表响应
/// </summary>
/// <param name="Items">储藏项数组</param>
public sealed record CodeGitStashListDto(
    CodeGitStashItemDto[] Items);

/// <summary>
/// 描述本机 SSH 公钥条目
/// </summary>
/// <param name="Name">文件名</param>
/// <param name="Algorithm">算法类型</param>
/// <param name="PublicKey">公钥内容</param>
/// <param name="Fingerprint">摘要指纹</param>
/// <param name="Path">私钥或公钥路径</param>
public sealed record CodeSshKeyItemDto(
    string Name,
    string Algorithm,
    string PublicKey,
    string Fingerprint,
    string Path);

/// <summary>
/// 描述本机 SSH 公钥列表响应
/// </summary>
/// <param name="Items">SSH 密钥集合</param>
public sealed record CodeSshKeyListDto(
    CodeSshKeyItemDto[] Items);

/// <summary>
/// 描述解决方案文件项
/// </summary>
/// <param name="Name">文件名</param>
/// <param name="RelativePath">相对路径</param>
/// <param name="Format">格式标识</param>
/// <param name="ProjectPaths">关联工程相对路径</param>
public sealed record CodeSolutionFileDto(
    string Name,
    string RelativePath,
    string Format,
    string[] ProjectPaths);

/// <summary>
/// 描述工程 NuGet 包引用
/// </summary>
/// <param name="Id">包标识</param>
/// <param name="Version">版本号</param>
public sealed record CodeSolutionPackageDto(
    string Id,
    string Version);

/// <summary>
/// 描述单个 .NET 工程信息
/// </summary>
/// <param name="Name">工程名</param>
/// <param name="RelativePath">工程文件相对路径</param>
/// <param name="Folder">解决方案目录名</param>
/// <param name="Sdk">MSBuild SDK 名</param>
/// <param name="TargetFramework">目标框架</param>
/// <param name="OutputType">输出类型</param>
/// <param name="IsTestProject">是否为测试工程</param>
/// <param name="ProjectReferences">工程引用路径列表</param>
/// <param name="Packages">包引用列表</param>
public sealed record CodeSolutionProjectDto(
    string Name,
    string RelativePath,
    string? Folder,
    string Sdk,
    string TargetFramework,
    string OutputType,
    bool IsTestProject,
    string[] ProjectReferences,
    CodeSolutionPackageDto[] Packages);

/// <summary>
/// 描述解决方案扫描响应
/// </summary>
/// <param name="RootPath">工作区根目录</param>
/// <param name="DotnetVersion">探测到的 dotnet SDK 版本</param>
/// <param name="Solutions">解决方案数组</param>
/// <param name="Projects">工程数组</param>
public sealed record CodeSolutionInspectResultDto(
    string RootPath,
    string? DotnetVersion,
    CodeSolutionFileDto[] Solutions,
    CodeSolutionProjectDto[] Projects);

/// <summary>
/// 描述解决方案构建请求
/// </summary>
/// <param name="RootPath">工作区根目录</param>
/// <param name="TargetRelativePath">可选目标相对路径</param>
/// <param name="Configuration">可选编译配置</param>
/// <param name="NoRestore">是否跳过还原</param>
public sealed record CodeSolutionBuildRequest(
    string RootPath,
    string? TargetRelativePath = null,
    string? Configuration = null,
    bool NoRestore = false);

/// <summary>
/// 描述单条编译诊断
/// </summary>
/// <param name="Severity">严重级别 (error 或 warning)</param>
/// <param name="Code">诊断代码</param>
/// <param name="Message">描述文本</param>
/// <param name="RelativePath">相对路径</param>
/// <param name="Line">行号</param>
/// <param name="Column">列号</param>
public sealed record CodeSolutionDiagnosticDto(
    string Severity,
    string Code,
    string Message,
    string RelativePath,
    int Line,
    int Column);

/// <summary>
/// 描述解决方案构建结果
/// </summary>
/// <param name="Target">目标名称</param>
/// <param name="Succeeded">是否成功</param>
/// <param name="ExitCode">退出码</param>
/// <param name="DurationMs">耗时毫秒</param>
/// <param name="ErrorCount">错误数</param>
/// <param name="WarningCount">警告数</param>
/// <param name="Diagnostics">诊断明细</param>
/// <param name="Output">完整输出</param>
public sealed record CodeSolutionBuildResultDto(
    string Target,
    bool Succeeded,
    int ExitCode,
    long DurationMs,
    int ErrorCount,
    int WarningCount,
    CodeSolutionDiagnosticDto[] Diagnostics,
    string Output);

/// <summary>
/// 描述解决方案测试请求
/// </summary>
/// <param name="RootPath">工作区根目录</param>
/// <param name="TargetRelativePath">可选目标相对路径</param>
/// <param name="Filter">可选筛选表达式</param>
/// <param name="NoBuild">是否跳过编译</param>
public sealed record CodeSolutionTestRequest(
    string RootPath,
    string? TargetRelativePath = null,
    string? Filter = null,
    bool NoBuild = false);

/// <summary>
/// 描述单条测试用例结果
/// </summary>
/// <param name="Name">测试名称</param>
/// <param name="Outcome">状态 (passed, failed 或 skipped)</param>
/// <param name="DurationMs">耗时毫秒</param>
/// <param name="ErrorMessage">失败消息</param>
/// <param name="StackTrace">堆栈文本</param>
public sealed record CodeSolutionTestCaseDto(
    string Name,
    string Outcome,
    long DurationMs,
    string? ErrorMessage,
    string? StackTrace);

/// <summary>
/// 描述解决方案测试结果
/// </summary>
/// <param name="Target">目标名称</param>
/// <param name="Succeeded">是否成功</param>
/// <param name="ExitCode">退出码</param>
/// <param name="DurationMs">耗时毫秒</param>
/// <param name="Total">总数</param>
/// <param name="Passed">通过数</param>
/// <param name="Failed">失败数</param>
/// <param name="Skipped">跳过数</param>
/// <param name="Cases">用例列表</param>
/// <param name="Output">原始输出</param>
public sealed record CodeSolutionTestResultDto(
    string Target,
    bool Succeeded,
    int ExitCode,
    long DurationMs,
    int Total,
    int Passed,
    int Failed,
    int Skipped,
    CodeSolutionTestCaseDto[] Cases,
    string Output);

/// <summary>
/// 描述 NuGet 包变更请求
/// </summary>
/// <param name="RootPath">工作区根目录</param>
/// <param name="ProjectRelativePath">工程相对路径</param>
/// <param name="Action">动作 (add 或 remove)</param>
/// <param name="PackageId">包标识</param>
/// <param name="Version">可选版本号</param>
public sealed record CodeSolutionPackageRequest(
    string RootPath,
    string ProjectRelativePath,
    string Action,
    string PackageId,
    string? Version = null);

/// <summary>
/// 描述工程引用变更请求
/// </summary>
/// <param name="RootPath">工作区根目录</param>
/// <param name="ProjectRelativePath">源工程相对路径</param>
/// <param name="TargetProjectRelativePath">目标工程相对路径</param>
/// <param name="Action">动作 (add 或 remove)</param>
public sealed record CodeSolutionReferenceRequest(
    string RootPath,
    string ProjectRelativePath,
    string TargetProjectRelativePath,
    string Action);

/// <summary>
/// 描述包或引用变更结果
/// </summary>
/// <param name="Action">动作标识</param>
/// <param name="Summary">摘要说明</param>
/// <param name="Output">原始输出</param>
public sealed record CodeSolutionMutationResultDto(
    string Action,
    string Summary,
    string Output);

/// <summary>
/// 描述工作区可运行或可调试的服务目标
/// </summary>
/// <param name="Id">稳定目标标识</param>
/// <param name="Name">显示名称</param>
/// <param name="Kind">目标类型 (dotnet-project, dotnet-test, npm-script, node-file, python-file, go-package, rust-crate)</param>
/// <param name="Group">一级分组名</param>
/// <param name="SubGroup">二级分组名</param>
/// <param name="RelativePath">项目或入口文件相对路径</param>
/// <param name="CwdRelativePath">工作目录相对路径</param>
/// <param name="AdapterId">推荐调试适配器标识</param>
/// <param name="CommandPreview">运行命令预览</param>
/// <param name="PackageManager">Node 包管理器标识</param>
/// <param name="ScriptName">Node 脚本名</param>
/// <param name="DefaultArgs">默认参数列表</param>
/// <param name="Env">默认环境变量键值</param>
/// <param name="Urls">推荐监听地址列表</param>
/// <param name="CanDebug">是否支持直接启动调试</param>
public sealed record CodeRunTargetDto(
    string Id,
    string Name,
    string Kind,
    string Group,
    string? SubGroup,
    string RelativePath,
    string CwdRelativePath,
    string? AdapterId,
    string CommandPreview,
    string? PackageManager,
    string? ScriptName,
    string[] DefaultArgs,
    Dictionary<string, string> Env,
    string[] Urls,
    bool CanDebug);

/// <summary>
/// 描述工作区可运行目标列表响应
/// </summary>
/// <param name="RootPath">工作区根目录</param>
/// <param name="Items">目标集合</param>
public sealed record CodeRunTargetListDto(
    string RootPath,
    CodeRunTargetDto[] Items);

/// <summary>
/// 描述活动运行会话快照
/// </summary>
/// <param name="SessionId">会话标识</param>
/// <param name="TargetId">目标标识</param>
/// <param name="RootPath">工作区根目录</param>
/// <param name="Name">显示名称</param>
/// <param name="Status">状态 (running 或 exited)</param>
/// <param name="Pid">进程号</param>
/// <param name="ExitCode">退出码</param>
/// <param name="StartedAtMs">启动毫秒时间戳</param>
public sealed record CodeRunSessionDto(
    string SessionId,
    string TargetId,
    string RootPath,
    string Name,
    string Status,
    int? Pid,
    int? ExitCode,
    long StartedAtMs);

/// <summary>
/// 描述运行会话列表响应
/// </summary>
/// <param name="Items">会话列表</param>
public sealed record CodeRunSessionListDto(
    CodeRunSessionDto[] Items);

/// <summary>
/// 描述停止运行会话请求
/// </summary>
/// <param name="SessionId">目标会话标识</param>
public sealed record CodeRunStopRequest(
    string SessionId);

/// <summary>
/// 描述 .NET 调试预构建请求
/// </summary>
/// <param name="RootPath">工作区根目录</param>
/// <param name="ProjectRelativePath">.csproj 相对路径</param>
/// <param name="Configuration">编译配置</param>
public sealed record CodePrepareDotNetDebugRequest(
    string RootPath,
    string ProjectRelativePath,
    string? Configuration = null);

/// <summary>
/// 描述 .NET 调试预构建结果
/// </summary>
/// <param name="Succeeded">是否成功</param>
/// <param name="ProgramPath">输出程序集绝对路径</param>
/// <param name="Cwd">推荐工作目录绝对路径</param>
/// <param name="Diagnostics">编译诊断数组</param>
/// <param name="Output">编译输出文本</param>
public sealed record CodePrepareDotNetDebugResultDto(
    bool Succeeded,
    string? ProgramPath,
    string? Cwd,
    CodeSolutionDiagnosticDto[] Diagnostics,
    string Output);

/// <summary>
/// 描述服务端推送给终端或运行流的 JSON 帧
/// </summary>
/// <param name="Type">帧类型 (ready, output, exit, pong, error)</param>
/// <param name="Data">可选输出文本</param>
/// <param name="ExitCode">可选退出码</param>
/// <param name="Timestamp">可选心跳时间戳</param>
/// <param name="Message">可选错误说明</param>
/// <param name="SessionId">可选运行会话标识</param>
/// <param name="Pid">可选进程号</param>
public sealed record CodeTerminalServerFrameDto(
    string Type,
    string? Data = null,
    int? ExitCode = null,
    long? Timestamp = null,
    string? Message = null,
    string? SessionId = null,
    int? Pid = null);

/// <summary>
/// 描述 Git 提交参数包裹体
/// </summary>
/// <param name="WorkspaceId">工作区标识或路径</param>
/// <param name="Message">提交信息</param>
public sealed record CodeGitActionPayload(
    string WorkspaceId,
    string? Message = null);

/// <summary>
/// 描述语言服务探测项
/// </summary>
/// <param name="LanguageId">语言标识</param>
/// <param name="ServerId">服务标识</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="Available">本机是否已安装</param>
/// <param name="BinaryPath">探测到的可执行文件</param>
/// <param name="InstallHint">安装建议</param>
public sealed record CodeLspServerItemDto(
    string LanguageId,
    string ServerId,
    string DisplayName,
    bool Available,
    string? BinaryPath,
    string InstallHint);

/// <summary>
/// 描述语言服务清单响应
/// </summary>
/// <param name="Items">服务集合</param>
public sealed record CodeLspServerListDto(
    CodeLspServerItemDto[] Items);

/// <summary>
/// 描述调试适配器探测项
/// </summary>
/// <param name="AdapterId">适配器标识</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="Languages">支持语言数组</param>
/// <param name="Available">本机是否可用</param>
/// <param name="BinaryPath">可执行文件路径</param>
/// <param name="InstallHint">安装建议</param>
public sealed record CodeDapAdapterItemDto(
    string AdapterId,
    string DisplayName,
    string[] Languages,
    bool Available,
    string? BinaryPath,
    string InstallHint);

/// <summary>
/// 描述调试适配器清单响应
/// </summary>
/// <param name="Items">适配器数组</param>
public sealed record CodeDapAdapterListDto(
    CodeDapAdapterItemDto[] Items);

/// <summary>
/// 描述空列表响应占位
/// </summary>
/// <param name="Items">空字符串数组</param>
public sealed record CodeEmptyListDto(
    string[] Items);

/// <summary>
/// 描述后端运行状态响应
/// </summary>
/// <param name="Username">调用用户名</param>
/// <param name="Pid">进程号</param>
/// <param name="WorkspaceCount">已登记共享工作区数量</param>
public sealed record CodeStatusResponse(
    string Username,
    int Pid,
    int WorkspaceCount);

/// <summary>
/// 描述错误响应信封
/// </summary>
/// <param name="Code">稳定机器错误码</param>
/// <param name="Message">错误描述</param>
public sealed record CodeErrorDto(
    string Code,
    string Message);

/// <summary>
/// 描述 AI 生成提交消息响应
/// </summary>
/// <param name="Engine">引擎标识</param>
/// <param name="Model">模型标识</param>
/// <param name="Message">生成的提交消息纯文本</param>
public sealed record CodeCommitDraftResultDto(
    string Engine,
    string Model,
    string Message);

/// <summary>
/// 提供 MistyBerry Code Native AOT 零反射 JSON 序列化元数据
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(CodeCommitDraftResultDto))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonArray))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonObject))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonNode))]
[JsonSerializable(typeof(CodeWorkspaceItemDto))]
[JsonSerializable(typeof(CodeWorkspaceListDto))]
[JsonSerializable(typeof(CodeInspectRequest))]
[JsonSerializable(typeof(CodeInspectResultDto))]
[JsonSerializable(typeof(CodeTreeEntryDto))]
[JsonSerializable(typeof(CodeTreeResultDto))]
[JsonSerializable(typeof(CodeFileDto))]
[JsonSerializable(typeof(CodeWriteFileRequest))]
[JsonSerializable(typeof(CodeWriteFileResultDto))]
[JsonSerializable(typeof(CodeFileDiffDto))]
[JsonSerializable(typeof(CodeCreateEntryRequest))]
[JsonSerializable(typeof(CodeRenameEntryRequest))]
[JsonSerializable(typeof(CodeDeleteEntryRequest))]
[JsonSerializable(typeof(CodeEntryMutationDto))]
[JsonSerializable(typeof(CodeDeleteResultDto))]
[JsonSerializable(typeof(CodeUploadFileRequest))]
[JsonSerializable(typeof(CodeUploadFileResultDto))]
[JsonSerializable(typeof(CodeCopyFromHostRequest))]
[JsonSerializable(typeof(CodeCopyFromHostResultDto))]
[JsonSerializable(typeof(CodeDeleteWorkspaceResultDto))]
[JsonSerializable(typeof(CodeSearchRequest))]
[JsonSerializable(typeof(CodeSearchLineMatchDto))]
[JsonSerializable(typeof(CodeSearchFileMatchDto))]
[JsonSerializable(typeof(CodeSearchResultDto))]
[JsonSerializable(typeof(CodeReplaceRequest))]
[JsonSerializable(typeof(CodeReplaceResultDto))]
[JsonSerializable(typeof(CodeGitFileStatusDto))]
[JsonSerializable(typeof(CodeGitStatusDto))]
[JsonSerializable(typeof(CodeGitDiffDto))]
[JsonSerializable(typeof(CodeGitBlameLineDto))]
[JsonSerializable(typeof(CodeGitBlameResultDto))]
[JsonSerializable(typeof(CodeGitHeadContentDto))]
[JsonSerializable(typeof(CodeGitCommitResultDto))]
[JsonSerializable(typeof(CodeGitBranchItemDto))]
[JsonSerializable(typeof(CodeGitBranchListDto))]
[JsonSerializable(typeof(CodeGitCommitItemDto))]
[JsonSerializable(typeof(CodeGitLogResultDto))]
[JsonSerializable(typeof(CodeGitCommitDetailDto))]
[JsonSerializable(typeof(CodeGitCompareFileDto))]
[JsonSerializable(typeof(CodeGitCompareResultDto))]
[JsonSerializable(typeof(CodeGitRemoteItemDto))]
[JsonSerializable(typeof(CodeGitRemoteListDto))]
[JsonSerializable(typeof(CodeGitConnectionTestResultDto))]
[JsonSerializable(typeof(CodeGitSyncResultDto))]
[JsonSerializable(typeof(CodeGitBranchOperationResultDto))]
[JsonSerializable(typeof(CodeGitStashItemDto))]
[JsonSerializable(typeof(CodeGitStashListDto))]
[JsonSerializable(typeof(CodeSshKeyItemDto))]
[JsonSerializable(typeof(CodeSshKeyListDto))]
[JsonSerializable(typeof(CodeSolutionFileDto))]
[JsonSerializable(typeof(CodeSolutionPackageDto))]
[JsonSerializable(typeof(CodeSolutionProjectDto))]
[JsonSerializable(typeof(CodeSolutionInspectResultDto))]
[JsonSerializable(typeof(CodeSolutionBuildRequest))]
[JsonSerializable(typeof(CodeSolutionDiagnosticDto))]
[JsonSerializable(typeof(CodeSolutionBuildResultDto))]
[JsonSerializable(typeof(CodeSolutionTestRequest))]
[JsonSerializable(typeof(CodeSolutionTestCaseDto))]
[JsonSerializable(typeof(CodeSolutionTestResultDto))]
[JsonSerializable(typeof(CodeSolutionPackageRequest))]
[JsonSerializable(typeof(CodeSolutionReferenceRequest))]
[JsonSerializable(typeof(CodeSolutionMutationResultDto))]
[JsonSerializable(typeof(CodeRunTargetDto))]
[JsonSerializable(typeof(CodeRunTargetListDto))]
[JsonSerializable(typeof(CodeRunSessionDto))]
[JsonSerializable(typeof(CodeRunSessionListDto))]
[JsonSerializable(typeof(CodeRunStopRequest))]
[JsonSerializable(typeof(CodePrepareDotNetDebugRequest))]
[JsonSerializable(typeof(CodePrepareDotNetDebugResultDto))]
[JsonSerializable(typeof(CodeTerminalServerFrameDto))]
[JsonSerializable(typeof(CodeGitActionPayload))]
[JsonSerializable(typeof(CodeLspServerItemDto))]
[JsonSerializable(typeof(CodeLspServerListDto))]
[JsonSerializable(typeof(CodeDapAdapterItemDto))]
[JsonSerializable(typeof(CodeDapAdapterListDto))]
[JsonSerializable(typeof(CodeEmptyListDto))]
[JsonSerializable(typeof(CodeStatusResponse))]
[JsonSerializable(typeof(CodeErrorDto))]
internal sealed partial class CodeJsonContext : JsonSerializerContext
{
}
