using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using DevShield.Application.Pipeline;

namespace DevShield.Infrastructure.GitHub;

public static class RegressionArtifactReader
{
    public const int MaxArchiveBytes = 2 * 1024 * 1024;
    public const int MaxReportBytes = 256 * 1024;
    private const string FileName = "devshield-tests.json";

    public static ApprovedArtifact? Verify(ReadOnlyMemory<byte> bytes, long id, string? digest, long workflowRunId,
        int attempt, string job, string head)
    {
        if (bytes.Length is < 1 or > MaxArchiveBytes || digest is not { Length: 71 } ||
            !digest.StartsWith("sha256:", StringComparison.Ordinal) || !digest.AsSpan(7).ToString().All(Uri.IsHexDigit) ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes.Span), Convert.FromHexString(digest[7..])))
        {
            return null;
        }

        try
        {
            using var archive = new ZipArchive(new MemoryStream(bytes.ToArray()), ZipArchiveMode.Read);
            if (archive.Entries.Count != 1 || archive.Entries[0] is not { } entry || entry.FullName != FileName ||
                entry.Length is < 1 or > MaxReportBytes || entry.CompressedLength <= 0 ||
                entry.Length > entry.CompressedLength * 200 || (((entry.ExternalAttributes >> 16) & 0xF000) is not (0 or 0x8000)))
            {
                return null;
            }

            using var stream = entry.Open();
            using var report = new MemoryStream();
            var buffer = new byte[4096];
            int count;
            while ((count = stream.Read(buffer)) > 0)
            {
                if (report.Length + count > MaxReportBytes)
                {
                    return null;
                }

                report.Write(buffer, 0, count);
            }

            if (report.Length != entry.Length)
            {
                return null;
            }

            using var document = JsonDocument.Parse(report.ToArray(), new JsonDocumentOptions { MaxDepth = 4 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var fields = document.RootElement.EnumerateObject().ToDictionary(item => item.Name, item => item.Value,
                StringComparer.Ordinal);
            if (fields.Count != 9 || fields["version"].GetInt32() != 1 ||
                fields["runId"].GetInt64() != workflowRunId || fields["attempt"].GetInt32() != attempt ||
                fields["job"].GetString() != job || fields["headSha"].GetString() != head)
            {
                return null;
            }

            var total = fields["total"].GetInt32();
            var passed = fields["passed"].GetInt32();
            var failed = fields["failed"].GetInt32();
            var skipped = fields["skipped"].GetInt32();
            return total is > 0 and <= 1_000_000 && passed >= 0 && failed >= 0 && skipped >= 0 &&
                (long)passed + failed + skipped == total && passed + (long)failed > 0
                ? new ApprovedArtifact(id, digest, total, passed, failed, skipped) : null;
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or IOException or
            JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException)
        {
            return null;
        }
    }

    public static bool PermittedLocation(Uri? location) =>
        location is { IsAbsoluteUri: true, Scheme: "https", Port: 443, UserInfo.Length: 0 } &&
        (location.Host.EndsWith(".blob.core.windows.net", StringComparison.OrdinalIgnoreCase) ||
            location.Host.Equals("pipelines.actions.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
            location.Host.EndsWith(".actions.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
            location.Host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase));
}
