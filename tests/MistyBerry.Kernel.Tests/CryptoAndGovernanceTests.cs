using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Tpm2;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Core;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证 Shamir 门限分割, 分区销毁, 节点 E2EE, TPM 封装, 审计哈希链与治理时间锁原语
/// </summary>
public sealed class CryptoAndGovernanceTests
{
    /// <summary>
    /// 验证 Shamir 2-of-3 任意两片精确重构, 单片无法恢复与篡改检测
    /// </summary>
    [Fact]
    public void ShamirTwoOfThreeRecoversAndDetectsTampering()
    {
        var secret = Encoding.UTF8.GetBytes("mistyberry-master-secret-material-2026");
        var shares = ShamirSecretSharing.Split(secret, threshold: 2, shareCount: 3);
        Assert.Equal(3, shares.Length);

        // 任意 2-of-3 组合与全部 3 片均应精确还原原始秘密
        Assert.Equal(secret, ShamirSecretSharing.Combine([shares[0], shares[1]]));
        Assert.Equal(secret, ShamirSecretSharing.Combine([shares[0], shares[2]]));
        Assert.Equal(secret, ShamirSecretSharing.Combine([shares[1], shares[2]]));
        Assert.Equal(secret, ShamirSecretSharing.Combine(shares));

        // 仅 1 片必须拒绝重构
        Assert.ThrowsAny<CryptographicException>(() => ShamirSecretSharing.Combine([shares[0]]));

        // 1 片加随机伪造片必须因 SHA-256 完整性校验失败而拒绝
        var bogusData = RandomNumberGenerator.GetBytes(shares[0].Data.Length);
        var bogusShare = new ShamirShare(2, bogusData, ShamirSecretSharing.ComputeShareChecksum(2, bogusData));
        Assert.ThrowsAny<CryptographicException>(() => ShamirSecretSharing.Combine([shares[0], bogusShare]));

        // 篡改分片载荷字节必须触发分片校验和拒绝
        var tamperedData = shares[1].Data.ToArray();
        tamperedData[0] ^= 0x01;
        Assert.ThrowsAny<CryptographicException>(() =>
            ShamirSecretSharing.Combine([shares[0], new ShamirShare(shares[1].Index, tamperedData, shares[1].Checksum)]));

        // 即使攻击者同时重算分片校验和, 嵌入式秘密 SHA-256 校验仍必须拒绝
        var forgedChecksum = ShamirSecretSharing.ComputeShareChecksum(shares[1].Index, tamperedData);
        Assert.ThrowsAny<CryptographicException>(() =>
            ShamirSecretSharing.Combine([shares[0], new ShamirShare(shares[1].Index, tamperedData, forgedChecksum)]));

        // 重复索引必须拒绝
        Assert.ThrowsAny<CryptographicException>(() => ShamirSecretSharing.Combine([shares[0], shares[0]]));

        // 3-of-5 门限下 2 片无法重构, 任意 3 片精确还原
        var fiveShares = ShamirSecretSharing.Split(secret, threshold: 3, shareCount: 5);
        Assert.ThrowsAny<CryptographicException>(() => ShamirSecretSharing.Combine([fiveShares[0], fiveShares[1]]));
        Assert.Equal(secret, ShamirSecretSharing.Combine([fiveShares[0], fiveShares[2], fiveShares[4]]));
    }

    /// <summary>
    /// 验证分区随机 DEK 封装隔离与单分区不可逆加密销毁
    /// </summary>
    [Fact]
    public void PartitionKeyEnvelopeSupportsIsolatedCryptoShredding()
    {
        var masterKek = RandomNumberGenerator.GetBytes(32);
        var dekA = PartitionKeyEnvelope.CreatePartitionKey();
        var dekB = PartitionKeyEnvelope.CreatePartitionKey();
        Assert.Equal(32, dekA.Length);
        Assert.NotEqual(dekA, dekB);

        var wrappedA = PartitionKeyEnvelope.Wrap(masterKek, "partition-a", dekA);
        var wrappedB = PartitionKeyEnvelope.Wrap(masterKek, "partition-b", dekB);
        var plaintextA = "tenant-a-sensitive-payload"u8.ToArray();
        var plaintextB = "tenant-b-sensitive-payload"u8.ToArray();

        var cipherA = PartitionKeyEnvelope.Encrypt(masterKek, "partition-a", wrappedA, plaintextA, "doc-1"u8);
        var cipherB = PartitionKeyEnvelope.Encrypt(masterKek, "partition-b", wrappedB, plaintextB, "doc-2"u8);

        Assert.Equal(plaintextA, PartitionKeyEnvelope.Decrypt(masterKek, "partition-a", wrappedA, cipherA, "doc-1"u8));
        Assert.Equal(plaintextB, PartitionKeyEnvelope.Decrypt(masterKek, "partition-b", wrappedB, cipherB, "doc-2"u8));

        // 跨分区替换封装密钥或附加上下文必须被 AEAD 拒绝
        Assert.ThrowsAny<CryptographicException>(() =>
            PartitionKeyEnvelope.Decrypt(masterKek, "partition-a", wrappedB, cipherA, "doc-1"u8));
        Assert.ThrowsAny<CryptographicException>(() =>
            PartitionKeyEnvelope.Decrypt(masterKek, "partition-a", wrappedA, cipherA, "doc-wrong"u8));

        // 销毁分区 A 的 DEK 后, 即使主 KEK 完好也永久无法解密 A, 而分区 B 正常
        CryptographicOperations.ZeroMemory(dekA);
        CryptographicOperations.ZeroMemory(wrappedA);
        Assert.ThrowsAny<CryptographicException>(() =>
            PartitionKeyEnvelope.Decrypt(masterKek, "partition-a", wrappedA, cipherA, "doc-1"u8));
        Assert.ThrowsAny<CryptographicException>(() =>
            PartitionKeyEnvelope.Decrypt(masterKek, "partition-a", [], cipherA, "doc-1"u8));
        Assert.Equal(plaintextB, PartitionKeyEnvelope.Decrypt(masterKek, "partition-b", wrappedB, cipherB, "doc-2"u8));
    }

    /// <summary>
    /// 验证节点身份签名, ECDH 共享密钥对称性与认证端到端加密信封
    /// </summary>
    [Fact]
    public void NodeIdentityCryptoSupportsSignaturesAndAuthenticatedE2ee()
    {
        var alice = NodeIdentityCrypto.Generate();
        var bob = NodeIdentityCrypto.Generate();
        var mallory = NodeIdentityCrypto.Generate();
        Assert.NotEqual(alice.NodeId, bob.NodeId);

        var message = "cluster-replication-frame"u8.ToArray();
        var signature = NodeIdentityCrypto.Sign(message, alice.SigningPrivateKeyPem);
        Assert.True(NodeIdentityCrypto.Verify(message, signature, alice.SigningPublicKeyPem));
        Assert.False(NodeIdentityCrypto.Verify("tampered"u8, signature, alice.SigningPublicKeyPem));
        Assert.False(NodeIdentityCrypto.Verify(message, signature, mallory.SigningPublicKeyPem));

        var keyFromAlice = NodeIdentityCrypto.DeriveSharedKey(
            alice.AgreementPrivateKeyPem,
            bob.AgreementPublicKeyPem,
            "channel-1"u8);
        var keyFromBob = NodeIdentityCrypto.DeriveSharedKey(
            bob.AgreementPrivateKeyPem,
            alice.AgreementPublicKeyPem,
            "channel-1"u8);
        var otherContext = NodeIdentityCrypto.DeriveSharedKey(
            bob.AgreementPrivateKeyPem,
            alice.AgreementPublicKeyPem,
            "channel-2"u8);
        Assert.Equal(keyFromAlice, keyFromBob);
        Assert.NotEqual(keyFromAlice, otherContext);

        var firstEnvelope = NodeIdentityCrypto.SealForPeer(message, alice, bob.ToPublicIdentity(), "frame-1"u8);
        var secondEnvelope = NodeIdentityCrypto.SealForPeer(message, alice, bob.ToPublicIdentity(), "frame-1"u8);
        Assert.NotEqual(firstEnvelope.EphemeralPublicKeyPem, secondEnvelope.EphemeralPublicKeyPem);

        var opened = NodeIdentityCrypto.OpenFromPeer(firstEnvelope, bob, alice.ToPublicIdentity(), "frame-1"u8);
        Assert.Equal(message, opened);

        // 篡改密文, 附加上下文或伪造发送方均必须拒绝
        var cipherBytes = Base64UrlCodec.Decode(firstEnvelope.CiphertextBase64Url);
        cipherBytes[^1] ^= 0x01;
        var tamperedEnvelope = firstEnvelope with { CiphertextBase64Url = Base64UrlCodec.Encode(cipherBytes) };
        Assert.ThrowsAny<CryptographicException>(() =>
            NodeIdentityCrypto.OpenFromPeer(tamperedEnvelope, bob, alice.ToPublicIdentity(), "frame-1"u8));
        Assert.ThrowsAny<CryptographicException>(() =>
            NodeIdentityCrypto.OpenFromPeer(firstEnvelope, bob, alice.ToPublicIdentity(), "frame-wrong"u8));
        Assert.ThrowsAny<CryptographicException>(() =>
            NodeIdentityCrypto.OpenFromPeer(firstEnvelope, bob, mallory.ToPublicIdentity(), "frame-1"u8));
        Assert.ThrowsAny<CryptographicException>(() =>
            NodeIdentityCrypto.OpenFromPeer(firstEnvelope, mallory, alice.ToPublicIdentity(), "frame-1"u8));
    }

    /// <summary>
    /// 验证 MasterKeyProvider 在 TPM 2.0 可用时自动密封解封并在不可用时平滑回退
    /// </summary>
    [Fact]
    public void MasterKeyProviderSealsUnsealsAndFallsBackGracefully()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var bridge = new FakeTpmHostBridge(available: true);
            var initial = new MasterKeyProvider(tempDir, bridge);
            Assert.True(initial.IsTpmSealed);
            Assert.Equal("tpm2", initial.KeySource);
            Assert.True(File.Exists(Path.Combine(tempDir, MasterKeyProvider.TpmSealedFileName)));
            Assert.True(File.Exists(Path.Combine(tempDir, MasterKeyProvider.RawKeyFileName)));

            // TPM 不可用时优雅回退至 master.key 并保持派生子密钥一致
            bridge.Available = false;
            var fallback = new MasterKeyProvider(tempDir, bridge);
            Assert.False(fallback.IsTpmSealed);
            Assert.Equal("file", fallback.KeySource);
            Assert.Equal(initial.Vault, fallback.Vault);

            // 仅保留 TPM 密封块且 TPM 恢复可用时应成功解封出相同主密钥
            File.Delete(Path.Combine(tempDir, MasterKeyProvider.RawKeyFileName));
            bridge.Available = true;
            var unsealed = new MasterKeyProvider(tempDir, bridge);
            Assert.True(unsealed.IsTpmSealed);
            Assert.Equal("tpm2", unsealed.KeySource);
            Assert.Equal(initial.Vault, unsealed.Vault);

            // 若密封块存在但 TPM 不可用且无回退文件, 必须快速失败而不是生成新密钥
            bridge.Available = false;
            Assert.Throws<CryptographicException>(() => new MasterKeyProvider(tempDir, bridge));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 验证月度审计库的增量迁移, 不可变条目触发器与 SHA-256 哈希链篡改检测
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task RollingAuditStoreVerifiesHashChainAndDetectsTampering()
    {
        var tempDir = CreateTempDirectory();
        const string month = "2026-04";
        var baseTime = new DateTimeOffset(2026, 4, 15, 8, 0, 0, TimeSpan.Zero);
        try
        {
            // 先构造旧版 v1 审计库并插入一条无哈希历史记录, 验证增量迁移兼容性
            var legacyDbPath = Path.Combine(tempDir, "os_audit_2026_04.db");
            using (var legacyDb = new SqliteDatabase(legacyDbPath))
            {
                await legacyDb.ApplyMigrationsAsync([new SqliteMigration(1, "audit_events", """
                    CREATE TABLE audit_events (id INTEGER PRIMARY KEY, category TEXT NOT NULL, action TEXT NOT NULL,
                        actor_account_id INTEGER NULL, actor_username TEXT NOT NULL, target TEXT NOT NULL,
                        outcome TEXT NOT NULL, detail TEXT NOT NULL, client_ip TEXT NOT NULL, created_at_ms INTEGER NOT NULL);
                    CREATE INDEX ix_audit_events_created ON audit_events(created_at_ms DESC);
                    """)]);
                await legacyDb.ExecuteWriteAsync("""
                    INSERT INTO audit_events VALUES(100,'legacy','legacy.action',NULL,'system','legacy','success','old','127.0.0.1',$ts)
                    """, p => p.AddWithValue("$ts", baseTime.AddMinutes(-5).ToUnixTimeMilliseconds()));
            }

            string dissentId;
            using (var store = new RollingAuditStore(tempDir))
            {
                await store.RecordAsync("auth", "auth.login", "alice", 1, "session-1", "success", "ok", "10.0.0.1", baseTime);
                dissentId = await store.RecordTypedAsync(
                    "governance",
                    "governance.dissent.recorded",
                    "bob",
                    2,
                    "policy-1",
                    "recorded",
                    "oppose emergency change",
                    "10.0.0.2",
                    RollingAuditStore.EntryKindDissentingOpinion,
                    baseTime.AddSeconds(10));
                _ = await store.RecordTypedAsync(
                    "governance",
                    "governance.timelock.break_glass_override",
                    "alice",
                    1,
                    "tl-1",
                    "success",
                    "incident-42",
                    "10.0.0.1",
                    RollingAuditStore.EntryKindPactOverride,
                    baseTime.AddSeconds(20));

                var verified = await store.VerifyChainAsync(month);
                Assert.True(verified.IsValid);
                Assert.Equal(4, verified.TotalCount);
                Assert.Equal(3, verified.VerifiedCount);
                Assert.Equal(1, verified.LegacyUnchainedCount);
                Assert.NotNull(verified.HeadHash);
                Assert.Null(verified.BrokenAtEventId);
            }

            // 数据库触发器必须阻止修改或删除 dissenting_opinion 与 pact_override 记录
            using (var rawDb = new SqliteDatabase(legacyDbPath))
            {
                await Assert.ThrowsAnyAsync<Exception>(() =>
                    rawDb.ExecuteWriteAsync(
                        "UPDATE audit_events SET detail='rewritten' WHERE id=$id",
                        p => p.AddWithValue("$id", long.Parse(dissentId))));
                await Assert.ThrowsAnyAsync<Exception>(() =>
                    rawDb.ExecuteWriteAsync(
                        "DELETE FROM audit_events WHERE entry_kind='pact_override'"));

                // 模拟外部篡改普通审计行内容, 哈希链校验必须精确检出损坏节点
                await rawDb.ExecuteWriteAsync(
                    "UPDATE audit_events SET detail='tampered' WHERE action='auth.login'");
            }

            using (var store = new RollingAuditStore(tempDir))
            {
                var broken = await store.VerifyChainAsync(month);
                Assert.False(broken.IsValid);
                Assert.Equal("entry_hash_mismatch", broken.Error);
                Assert.NotNull(broken.BrokenAtEventId);
            }
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 验证时间锁单调冷静期, 墙上时钟篡改抵抗, 应急旁路与审批票据完整生命周期
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task GovernanceEnforcesMonotonicTimeLockAndConsentLifecycle()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            using var coreDb = new SqliteDatabase(Path.Combine(tempDir, "os_core.db"));
            var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(
                typeof(KernelApplication).Assembly,
                "MistyBerry.Kernel.Migrations.Core.");
            await coreDb.ApplyMigrationsAsync(migrations);
            using var auditStore = new RollingAuditStore(tempDir);

            long monotonicMs = 1_000_000;
            var utcNow = new DateTimeOffset(2026, 4, 20, 2, 30, 0, TimeSpan.Zero);
            var policy = new GovernancePolicyOptions(
                DefaultCoolingOffSeconds: 180,
                DefaultChallengeExpirySeconds: 900,
                ProtectedWindowStartHourUtc: 1,
                ProtectedWindowEndHourUtc: 5);

            var service = new GovernanceService(
                coreDb,
                auditStore,
                policy,
                monotonicClockMs: () => monotonicMs,
                utcClock: () => utcNow,
                breakGlassPredicate: ctx =>
                    ctx.IsAdmin && ctx.HasActiveSudo && ctx.BreakGlassCode == "EMERGENCY-2026");

            const string digest = "sha256:abcdef0123456789";
            var challenge = await service.CreateTimeLockAsync(
                new CreateTimeLockRequest("firewall.reset", digest, "reset rules"),
                actorAccountId: 10,
                actorUsername: "admin",
                clientIp: "10.0.0.1");
            Assert.True(challenge.ProtectedWindowActive);
            Assert.Equal("01:00-05:00Z", challenge.ProtectedWindowLabel);

            // 即使墙上时钟向前跳跃, 单调时钟未满 180s 仍必须阻止核销
            utcNow = utcNow.AddMinutes(5);
            monotonicMs += 30_000;
            var early = await service.ConsumeTimeLockAsync(
                new ConsumeTimeLockRequest(challenge.ChallengeToken, digest),
                10,
                "admin",
                isAdmin: true,
                hasActiveSudo: true,
                "10.0.0.1");
            Assert.False(early.Allowed);
            Assert.Equal("timelock_cooling_off", early.ErrorCode);
            Assert.Equal(150, early.RemainingSeconds);

            // 错误操作摘要必须被拒绝
            var mismatch = await service.ConsumeTimeLockAsync(
                new ConsumeTimeLockRequest(challenge.ChallengeToken, "sha256:wrong"),
                10,
                "admin",
                isAdmin: true,
                hasActiveSudo: true,
                "10.0.0.1");
            Assert.False(mismatch.Allowed);
            Assert.Equal("timelock_digest_mismatch", mismatch.ErrorCode);

            // 模拟重启导致单调时钟回退时必须 fail-closed
            var savedMono = monotonicMs;
            monotonicMs = 500;
            var regressed = await service.ConsumeTimeLockAsync(
                new ConsumeTimeLockRequest(challenge.ChallengeToken, digest),
                10,
                "admin",
                isAdmin: true,
                hasActiveSudo: true,
                "10.0.0.1");
            Assert.False(regressed.Allowed);
            Assert.Equal("timelock_clock_reset", regressed.ErrorCode);
            monotonicMs = savedMono;

            // 单调时钟推进至 180s 后允许一次性核销, 再次重放被拒绝
            monotonicMs += 150_000;
            var allowed = await service.ConsumeTimeLockAsync(
                new ConsumeTimeLockRequest(challenge.ChallengeToken, digest),
                10,
                "admin",
                isAdmin: true,
                hasActiveSudo: true,
                "10.0.0.1");
            Assert.True(allowed.Allowed);
            Assert.False(allowed.BreakGlassUsed);
            Assert.NotNull(allowed.AuditEventId);

            var replay = await service.ConsumeTimeLockAsync(
                new ConsumeTimeLockRequest(challenge.ChallengeToken, digest),
                10,
                "admin",
                isAdmin: true,
                hasActiveSudo: true,
                "10.0.0.1");
            Assert.False(replay.Allowed);
            Assert.Equal("timelock_not_active", replay.ErrorCode);

            // 应急旁路未通过判定时拒绝, 通过时写入不可变 pact_override 审计记录
            var bgChallenge = await service.CreateTimeLockAsync(
                new CreateTimeLockRequest("disk.wipe", "sha256:9999", "emergency"),
                10,
                "admin",
                "10.0.0.1");
            var bgDenied = await service.ConsumeTimeLockAsync(
                new ConsumeTimeLockRequest(bgChallenge.ChallengeToken, "sha256:9999", BreakGlass: true, BreakGlassReason: "urgent", BreakGlassCode: "BAD"),
                10,
                "admin",
                isAdmin: true,
                hasActiveSudo: true,
                "10.0.0.1");
            Assert.False(bgDenied.Allowed);
            Assert.Equal("break_glass_denied", bgDenied.ErrorCode);

            var bgOk = await service.ConsumeTimeLockAsync(
                new ConsumeTimeLockRequest(bgChallenge.ChallengeToken, "sha256:9999", BreakGlass: true, BreakGlassReason: "sev0 incident", BreakGlassCode: "EMERGENCY-2026"),
                10,
                "admin",
                isAdmin: true,
                hasActiveSudo: true,
                "10.0.0.1");
            Assert.True(bgOk.Allowed);
            Assert.True(bgOk.BreakGlassUsed);
            Assert.NotNull(bgOk.AuditEventId);

            // 验证审批票据 pending -> approved, 重复审批拒绝, 拒绝+异议记录以及过期票据
            var ticket1 = await service.CreateConsentTicketAsync(
                new CreateConsentTicketRequest("policy.update", "sha256:t1", "Update Policy", "Need change", ExpiresInSeconds: 600),
                11,
                "operator",
                "10.0.0.2");
            Assert.Equal("pending", ticket1.Status);

            var (approved, approveErr) = await service.DecideConsentTicketAsync(
                ticket1.Id,
                approve: true,
                new DecideConsentTicketRequest("approved after review"),
                10,
                "admin",
                "10.0.0.1");
            Assert.Null(approveErr);
            Assert.Equal("approved", approved!.Status);
            Assert.NotNull(approved.AuditEventId);

            var (_, dupErr) = await service.DecideConsentTicketAsync(
                ticket1.Id,
                approve: false,
                new DecideConsentTicketRequest("changed mind"),
                10,
                "admin",
                "10.0.0.1");
            Assert.Equal("consent_already_decided", dupErr);

            var ticket2 = await service.CreateConsentTicketAsync(
                new CreateConsentTicketRequest("key.export", "sha256:t2", "Export Key", "Audit request", ExpiresInSeconds: 600),
                11,
                "operator",
                "10.0.0.2");
            var (rejected, rejectErr) = await service.DecideConsentTicketAsync(
                ticket2.Id,
                approve: false,
                new DecideConsentTicketRequest("unsafe export", RecordDissent: true),
                10,
                "admin",
                "10.0.0.1");
            Assert.Null(rejectErr);
            Assert.Equal("rejected", rejected!.Status);

            var ticket3 = await service.CreateConsentTicketAsync(
                new CreateConsentTicketRequest("service.stop", "sha256:t3", "Stop Svc", "Maintenance", ExpiresInSeconds: 60),
                11,
                "operator",
                "10.0.0.2");
            utcNow = utcNow.AddSeconds(120);
            var (expired, expiredErr) = await service.DecideConsentTicketAsync(
                ticket3.Id,
                approve: true,
                new DecideConsentTicketRequest("too late"),
                10,
                "admin",
                "10.0.0.1");
            Assert.Equal("consent_expired", expiredErr);
            Assert.Equal("expired", expired!.Status);

            await coreDb.ExecuteWriteAsync("""
                INSERT INTO accounts(id,username,display_name,password_hash,is_admin,created_at_ms,updated_at_ms)
                  VALUES(11,'operator','operator','none',1,1,1);
                INSERT INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,manifest_json,installed_at_ms,updated_at_ms) VALUES('writer','Writer','1',1,1,'publisher','{}',1,1);
                INSERT INTO app_capability_grants VALUES('writer','workspace.rw',11,1);
                """);
            var export = new ApprovedExport("writer", "1", "task-1", "report", "sample");
            var ticket = await service.CreateConsentTicketAsync(new CreateConsentTicketRequest(
                "export.create", export.Digest(11), "Report", "test"), 11, "operator", "local");
            var exportId = SnowflakeId.Parse(ticket.Id);
            Assert.False(await service.ExecuteExportAsync(exportId, 11, export, tempDir, default));
            await service.DecideConsentTicketAsync(ticket.Id, true, new DecideConsentTicketRequest("ok"), 10, "admin", "local");
            Assert.False(await service.ExecuteExportAsync(exportId, 11, export with { Content = "changed" }, tempDir, default));
            Assert.False(await service.ExecuteExportAsync(exportId, 12, export, tempDir, default));
            await coreDb.ExecuteWriteAsync("UPDATE installed_apps SET active_version='2' WHERE app_id='writer'");
            Assert.False(await service.ExecuteExportAsync(exportId, 11, export, tempDir, default));
            await coreDb.ExecuteWriteAsync("UPDATE installed_apps SET active_version='1' WHERE app_id='writer'");
            var target = Path.Combine(tempDir, "11", "writer", "report.txt");
            Assert.False(File.Exists(target));
            var attempts = await Task.WhenAll(
                service.ExecuteExportAsync(exportId, 11, export, tempDir, default),
                service.ExecuteExportAsync(exportId, 11, export, tempDir, default));
            Assert.Single(attempts, result => result);
            Assert.False(await service.ExecuteExportAsync(exportId, 11, export, tempDir, default));
            Assert.Equal("sample", await File.ReadAllTextAsync(target));

            // 模拟原子移动完成后未收到回执, 再次提交只能确认而不能改写
            await coreDb.ExecuteWriteAsync("UPDATE governance_consent_tickets SET status='executing' WHERE id=$id",
                p => p.AddWithValue("$id", exportId));
            utcNow = utcNow.AddDays(8);
            var timestamp = File.GetLastWriteTimeUtc(target);
            Assert.True(await service.ExecuteExportAsync(exportId, 11, export, tempDir, default,
                _ => throw new InvalidOperationException()));
            Assert.Equal(timestamp, File.GetLastWriteTimeUtc(target));
            await coreDb.ExecuteWriteAsync("UPDATE governance_consent_tickets SET status='executing' WHERE id=$id",
                p => p.AddWithValue("$id", exportId));
            await File.WriteAllTextAsync(target, "changed externally");
            Assert.False(await service.ExecuteExportAsync(exportId, 11, export, tempDir, default));
            Assert.Equal("changed externally", await File.ReadAllTextAsync(target));
            File.Delete(target);
            Assert.False(await service.ExecuteExportAsync(exportId, 11, export, tempDir, default));
            Assert.False(File.Exists(target));

            var reversible = export with { TaskId = "task-2", Name = "undo" };
            var second = await service.CreateConsentTicketAsync(new CreateConsentTicketRequest(
                "export.create", reversible.Digest(11), "Report", "test"), 11, "operator", "local");
            var secondId = SnowflakeId.Parse(second.Id);
            await service.DecideConsentTicketAsync(second.Id, true, new DecideConsentTicketRequest("ok"), 10, "admin", "local");
            Assert.True(await service.ExecuteExportAsync(secondId, 11, reversible, tempDir, default));
            Assert.False(await service.RollbackExportAsync(secondId, 12, reversible, tempDir, default));
            Assert.False(await service.RollbackExportAsync(secondId, 11, export, tempDir, default));
            Assert.True(await service.RollbackExportAsync(secondId, 11, reversible, tempDir, default));
            Assert.False(await service.RollbackExportAsync(secondId, 11, reversible, tempDir, default));
            Assert.False(await service.ExecuteExportAsync(secondId, 11, reversible, tempDir, default));
            Assert.False(File.Exists(Path.Combine(tempDir, "11", "writer", "undo.txt")));
            Assert.Equal("sample", await File.ReadAllTextAsync(Path.Combine(tempDir, "11", "writer", $".{secondId}.reverted")));

            var chainCheck = await auditStore.VerifyChainAsync("2026-04");
            Assert.True(chainCheck.IsValid);
            Assert.True(chainCheck.VerifiedCount >= 10);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 创建独立临时测试目录
    /// </summary>
    /// <returns>临时目录完整路径</returns>
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "mistyberry-crypto-gov-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// 模拟支持 TPM 2.0 探测与密封解封的内存宿主机桥接实现
    /// </summary>
    /// <param name="available">初始 TPM 可用状态</param>
    private sealed class FakeTpmHostBridge(bool available) : IMistyBerryHostBridge
    {
        /// <summary>
        /// 模拟密封密钥
        /// </summary>
        private readonly byte[] _sealKey = RandomNumberGenerator.GetBytes(32);

        /// <summary>
        /// 获取或设置 TPM 设备是否模拟可用
        /// </summary>
        internal bool Available { get; set; } = available;

        /// <summary>
        /// 获取模拟宿主机代理套接字是否存在
        /// </summary>
        public bool IsSocketPresent => true;

        /// <summary>
        /// 返回模拟代理在线状态
        /// </summary>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>模拟代理状态</returns>
        public Task<HostAgentStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new HostAgentStatus("fake", 1, 0, "linux", 0));

        /// <summary>
        /// 处理模拟的 host.tpm.status, host.tpm.seal 与 host.tpm.unseal 调用
        /// </summary>
        /// <typeparam name="TResult">返回类型</typeparam>
        /// <param name="operation">操作名称</param>
        /// <param name="payloadJson">请求 JSON</param>
        /// <param name="resultTypeInfo">源生成返回元数据</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>模拟 RPC 结果</returns>
        public Task<TResult> InvokeAsync<TResult>(
            string operation,
            string? payloadJson,
            JsonTypeInfo<TResult> resultTypeInfo,
            CancellationToken cancellationToken = default)
        {
            var json = operation switch
            {
                "host.tpm.status" => JsonSerializer.Serialize(
                    new HostTpmStatusPayload(Available, "/dev/tpmrm0", "FAKE", "1.0"),
                    HostBridgeJsonContext.Default.HostTpmStatusPayload),
                "host.tpm.seal" => JsonSerializer.Serialize(
                    HandleSeal(payloadJson!),
                    HostBridgeJsonContext.Default.HostTpmSealResult),
                "host.tpm.unseal" => JsonSerializer.Serialize(
                    HandleUnseal(payloadJson!),
                    HostBridgeJsonContext.Default.HostTpmUnsealResult),
                _ => throw new HostBridgeException(404, "unknown_op", operation)
            };
            return Task.FromResult(JsonSerializer.Deserialize(json, resultTypeInfo)!);
        }

        /// <summary>
        /// 使用内存密钥模拟 TPM 密封
        /// </summary>
        /// <param name="payloadJson">密封请求 JSON</param>
        /// <returns>模拟密封块</returns>
        private HostTpmSealResult HandleSeal(string payloadJson)
        {
            var req = JsonSerializer.Deserialize(payloadJson, HostBridgeJsonContext.Default.HostTpmSealRequest)!;
            var plaintext = Convert.FromBase64String(req.PlaintextBase64);
            var cipher = AesGcmEnvelope.Encrypt(_sealKey, plaintext, "fake-tpm"u8);
            return new HostTpmSealResult(
                Convert.ToBase64String(cipher),
                Convert.ToBase64String("pub"u8.ToArray()),
                "/dev/tpmrm0");
        }

        /// <summary>
        /// 使用内存密钥模拟 TPM 解封
        /// </summary>
        /// <param name="payloadJson">解封请求 JSON</param>
        /// <returns>模拟解封结果</returns>
        private HostTpmUnsealResult HandleUnseal(string payloadJson)
        {
            var req = JsonSerializer.Deserialize(payloadJson, HostBridgeJsonContext.Default.HostTpmUnsealRequest)!;
            var cipher = Convert.FromBase64String(req.PrivateBlobBase64);
            var plaintext = AesGcmEnvelope.Decrypt(_sealKey, cipher, "fake-tpm"u8);
            return new HostTpmUnsealResult(Convert.ToBase64String(plaintext));
        }
    }
}
