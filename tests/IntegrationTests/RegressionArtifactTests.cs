using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using DevShield.Infrastructure.GitHub;

namespace DevShield.IntegrationTests;

public sealed class RegressionArtifactTests
{
    private static readonly string Head = new('a', 40);
    private static readonly string Report =
        $$"""{"version":1,"runId":17,"attempt":2,"job":"Regression","headSha":"{{Head}}","total":3,"passed":2,"failed":0,"skipped":1}""";

    [Fact]
    public void AcceptsOnlyTheExpectedReportDigestAndProvenance()
    {
        var zip = Archive("devshield-tests.json", Report);
        var verified = RegressionArtifactReader.Verify(zip, 5, Digest(zip), 17, 2, "Regression", Head);
        Assert.NotNull(verified);
        Assert.Equal(2, verified.Passed);
        Assert.Null(RegressionArtifactReader.Verify(zip, 5, Digest(zip), 17, 1, "Regression", Head));
        Assert.Null(RegressionArtifactReader.Verify(zip, 5, Digest(zip), 18, 2, "Regression", Head));
        Assert.Null(RegressionArtifactReader.Verify(zip, 5, Digest(zip), 17, 2, "Other job", Head));
        Assert.Null(RegressionArtifactReader.Verify(zip, 5, Digest(zip), 17, 2, "Regression", new string('b', 40)));
        Assert.Null(RegressionArtifactReader.Verify(zip, 5, "sha256:" + new string('0', 64), 17, 2, "Regression", Head));
    }

    [Theory]
    [InlineData("../devshield-tests.json")]
    [InlineData("/devshield-tests.json")]
    [InlineData("nested/devshield-tests.json")]
    [InlineData("devshield-tests.json.exe")]
    public void RejectsUnexpectedArchivePaths(string path) => Assert.Null(Verify(Archive(path, Report)));

    [Fact]
    public void RejectsSpecialEntriesExtraFilesInvalidSchemaAndOversizedPayloads()
    {
        Assert.Null(Verify(Archive("devshield-tests.json", Report, attributes: unchecked((int)0xA0000000))));
        Assert.Null(Verify(Archive("devshield-tests.json", Report, extraEntry: true)));
        Assert.Null(Verify(Archive("devshield-tests.json", Report.Replace("\"passed\":2", "\"passed\":10"))));
        Assert.Null(Verify(Archive("devshield-tests.json", Report.Replace("\"passed\":2", "\"passed\":2,\"passed\":2"))));
        Assert.Null(Verify(Archive("devshield-tests.json", new string('x', RegressionArtifactReader.MaxReportBytes + 1))));
        Assert.Null(Verify(new byte[RegressionArtifactReader.MaxArchiveBytes + 1]));
        Assert.False(RegressionArtifactReader.PermittedLocation(new Uri("https://objects.githubusercontent.com.example.org/test")));
        Assert.False(RegressionArtifactReader.PermittedLocation(new Uri("https://user@objects.githubusercontent.com/test")));
        Assert.False(RegressionArtifactReader.PermittedLocation(new Uri("http://objects.githubusercontent.com/test")));
        Assert.True(RegressionArtifactReader.PermittedLocation(new Uri("https://objects.githubusercontent.com/test")));
    }

    private static byte[] Archive(string path, string content, int attributes = 0, bool extraEntry = false)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry(path);
            entry.ExternalAttributes = attributes;
            using (var stream = entry.Open())
            {
                stream.Write(Encoding.UTF8.GetBytes(content));
            }
            if (extraEntry)
            {
                zip.CreateEntry("extra.txt");
            }
        }
        return output.ToArray();
    }

    private static object? Verify(byte[] zip) => RegressionArtifactReader.Verify(zip, 5, Digest(zip), 17, 2, "Regression", Head);
    private static string Digest(byte[] zip) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(zip));
}
