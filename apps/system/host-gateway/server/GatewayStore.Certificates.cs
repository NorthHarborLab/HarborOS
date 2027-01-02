using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MistyBerry.Gateway.Server;

/// <summary>
/// 保存网关证书元数据与单例续期策略
/// </summary>
internal sealed partial class GatewayStore
{
    /// <summary>
    /// 查询证书摘要并按当前时间计算有效期
    /// </summary>
    /// <param name="db">当前连接</param>
    /// <param name="id">可选的证书标识</param>
    /// <returns>不含私钥的证书集合</returns>
    private static Certificate[] ReadCertificates(SqliteConnection db, string? id)
    {
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id,name,sansJson,provider,issuer,subject,thumbprintSha256,notBefore,notAfter,
                       version,createdAtMs,autoRenew,renewBeforeDays,updatedAtMs,lastRenewedAtMs
                FROM gateway_certificates WHERE $id IS NULL OR id=$id ORDER BY updatedAtMs DESC,id
                """;
            cmd.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
            using (var reader = cmd.ExecuteReader())
            {
                var items = new List<Certificate>();
                var now = DateTimeOffset.UtcNow;
                while (reader.Read())
                {
                    var start = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(7));
                    var end = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(8));
                    items.Add(new Certificate(reader.GetString(0), reader.GetString(1),
                        JsonSerializer.Deserialize(reader.GetString(2), GatewayJson.Default.StringArray)!,
                        reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
                        start, end, (int)Math.Ceiling((end - now).TotalDays), end <= now, reader.GetInt32(9),
                        DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(10)), reader.GetBoolean(11),
                        reader.GetInt32(12), end <= now ? "expired" : start > now ? "pending" : "valid",
                        reader.GetInt64(13), reader.IsDBNull(14) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(14))));
                }
                return items.ToArray();
            }
        }
    }

    /// <summary>
    /// 列出已登记的证书
    /// </summary>
    /// <param name="id">可选证书标识</param>
    /// <returns>证书集合</returns>
    internal Certificate[] Certificates(string? id = null)
    {
        using (var db = Open())
        {
            return ReadCertificates(db, id);
        }
    }

    /// <summary>
    /// 对新签发或续期的证书保存公钥链与密钥引用
    /// </summary>
    /// <param name="input">证书参数</param>
    /// <param name="id">证书标识</param>
    /// <param name="domains">域名集合</param>
    /// <param name="provider">证书来源</param>
    /// <param name="cert">证书实例</param>
    /// <param name="pem">公开证书链</param>
    /// <param name="keyReference">私有密钥路径</param>
    /// <param name="current">续期前的证书版本</param>
    /// <returns>写入后的摘要</returns>
    internal Certificate Register(CertificateInput input, string id, string[] domains, string provider,
        X509Certificate2 cert, string pem, string keyReference, Certificate? current) => Write(db =>
    {
        if (current != null)
        {
            var previous = ReadCertificates(db, id).SingleOrDefault() ?? throw GatewayError.Missing();
            GatewayError.CheckVersion(previous.Version, current.Version);
        }
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO gateway_certificates(id,name,domain,sansJson,provider,certPem,keySecretRef,issuer,subject,
                    thumbprintSha256,notBefore,notAfter,autoRenew,renewBeforeDays,status,version,updatedAtMs,createdAtMs)
                VALUES($id,$name,$domain,$sans,$source,$pem,$ref,$issuer,$subject,$hash,$start,$end,$auto,$days,
                    CASE WHEN $end<=$now THEN 'expired' WHEN $start>$now THEN 'pending' ELSE 'valid' END,1,$now,$now)
                ON CONFLICT(id) DO UPDATE SET certPem=$pem,keySecretRef=$ref,thumbprintSha256=$hash,
                    notBefore=$start,notAfter=$end,status=excluded.status,version=version+1,updatedAtMs=$now,lastRenewedAtMs=$now
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$name", input.Name.Trim());
            cmd.Parameters.AddWithValue("$domain", domains[0]);
            cmd.Parameters.AddWithValue("$sans", JsonSerializer.Serialize(domains, GatewayJson.Default.StringArray));
            cmd.Parameters.AddWithValue("$source", provider);
            cmd.Parameters.AddWithValue("$pem", pem);
            cmd.Parameters.AddWithValue("$ref", keyReference);
            cmd.Parameters.AddWithValue("$issuer", cert.Issuer);
            cmd.Parameters.AddWithValue("$subject", cert.Subject);
            cmd.Parameters.AddWithValue("$hash", cert.GetCertHashString(HashAlgorithmName.SHA256));
            cmd.Parameters.AddWithValue("$start", new DateTimeOffset(cert.NotBefore).ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$end", new DateTimeOffset(cert.NotAfter).ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$auto", input.AutoRenew);
            cmd.Parameters.AddWithValue("$days", input.RenewBeforeDays);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
        return ReadCertificates(db, id).Single();
    });

    /// <summary>
    /// 更新证书续期配置或删除没有站点引用的证书
    /// </summary>
    /// <param name="id">证书标识</param>
    /// <param name="version">预期版本</param>
    /// <param name="input">续期设置, 删除时为空</param>
    /// <returns>更新后的摘要或删除前的摘要</returns>
    internal Certificate ChangeCertificate(string id, int version, RenewalInput? input) => Write(db =>
    {
        var current = ReadCertificates(db, id).SingleOrDefault() ?? throw GatewayError.Missing();
        GatewayError.CheckVersion(current.Version, version);
        using (var cmd = db.CreateCommand())
        {
            cmd.Parameters.AddWithValue("$id", id);
            if (input == null)
            {
                cmd.CommandText = "SELECT 1 FROM gateway_sites WHERE certificateId=$id LIMIT 1";
                if (cmd.ExecuteScalar() != null)
                {
                    throw new GatewayError(409, "gateway_certificate_in_use", "证书仍被站点引用", "Certificate is in use");
                }
                cmd.CommandText = "DELETE FROM gateway_certificates WHERE id=$id";
            }
            else
            {
                if (input.RenewBeforeDays is < 1 or > 90 || input.Name?.Trim().Length == 0)
                {
                    throw GatewayError.Invalid();
                }
                cmd.CommandText = """
                    UPDATE gateway_certificates SET name=$name,autoRenew=$auto,renewBeforeDays=$days,
                        version=version+1,updatedAtMs=$now WHERE id=$id
                    """;
                cmd.Parameters.AddWithValue("$name", input.Name?.Trim() ?? current.Name);
                cmd.Parameters.AddWithValue("$auto", input.AutoRenew);
                cmd.Parameters.AddWithValue("$days", input.RenewBeforeDays);
                cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }
            cmd.ExecuteNonQuery();
            return input == null ? current : ReadCertificates(db, id).Single();
        }
    });

    /// <summary>
    /// 读取或按修订标识替换唯一调度配置
    /// </summary>
    /// <param name="input">更新参数, 读取时为空</param>
    /// <returns>持久化调度设置</returns>
    internal Schedule RenewalSchedule(Schedule? input = null) => Write(db =>
    {
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT config FROM gateway_renewal_schedule WHERE id=1";
            var current = JsonSerializer.Deserialize((string)cmd.ExecuteScalar()!, GatewayJson.Default.Schedule)!;
            if (input == null)
            {
                return current;
            }
            if (input.Revision != null && input.Revision != current.Revision)
            {
                throw GatewayError.Conflict();
            }
            var cron = input.CronExpression?.Trim();
            if (input.ScheduleKind is not ("interval" or "cron") || input.DefaultRenewBeforeDays is < 1 or > 90 ||
                input.ScheduleKind == "interval" && input.IntervalSeconds is < 60 or > 31536000 ||
                input.ScheduleKind == "cron" && (cron == null || cron.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length is < 5 or > 7 ||
                    cron.Any(c => !char.IsAsciiLetterOrDigit(c) && !" *?,/-#".Contains(c))) ||
                !TimeZoneInfo.TryFindSystemTimeZoneById(input.TimeZoneId, out _))
            {
                throw GatewayError.Invalid();
            }
            var saved = input with
            {
                CronExpression = input.ScheduleKind == "cron" ? cron : null, Revision = Guid.NewGuid().ToString("N"),
                UpdatedAtUtc = DateTimeOffset.UtcNow, Synced = false
            };
            cmd.CommandText = "UPDATE gateway_renewal_schedule SET config=$config WHERE id=1";
            cmd.Parameters.AddWithValue("$config", JsonSerializer.Serialize(saved, GatewayJson.Default.Schedule));
            cmd.ExecuteNonQuery();
            return saved;
        }
    });
}
