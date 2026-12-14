using System.Security.Cryptography;
using System.Text;
using DevShield.Infrastructure.GitHub;

namespace DevShield.IntegrationTests;

public sealed class GitHubWebhookValidationTests
{
    [Fact]
    public void AcceptsOnlyHmacSha256OverTheExactRawBody()
    {
        const string secret = "fixture-webhook-secret";
        var body = Encoding.UTF8.GetBytes("{\"action\":\"opened\",\"number\":7}");
        var digest = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));
        var signature = "sha256=" + digest;

        Assert.True(GitHubWebhook.CheckSignature(body, signature, secret));
        Assert.False(GitHubWebhook.CheckSignature(Encoding.UTF8.GetBytes("{\"action\":\"opened\",\"number\":8}"), signature, secret));
        Assert.False(GitHubWebhook.CheckSignature(body, signature, "wrong-secret"));
        Assert.False(GitHubWebhook.CheckSignature(body, "sha1=" + digest, secret));
        Assert.False(GitHubWebhook.CheckSignature(body, "sha256=not-hex", secret));
        Assert.False(GitHubWebhook.CheckSignature(body, null, secret));
        Assert.False(GitHubWebhook.CheckSignature(body, signature, ""));
    }

    [Fact]
    public void RecognizesSupportedEventsAndIgnoresUnrelatedActions()
    {
        const string pushed = """{"ref":"refs/heads/main","installation":{"id":12},"repository":{"id":34}}""";
        Assert.Equal(34, GitHubWebhook.Read("push", Encoding.UTF8.GetBytes(pushed))?.RepositoryId);
        Assert.Null(GitHubWebhook.Read("push", Encoding.UTF8.GetBytes(pushed.Replace("heads", "tags"))));
        const string opened = """{"action":"opened","number":7,"installation":{"id":12},"repository":{"id":34}}""";
        const string unsupportedAction = """{"action":"labeled","number":7,"installation":{"id":12},"repository":{"id":34}}""";
        var parsed = GitHubWebhook.Read("pull_request", Encoding.UTF8.GetBytes(opened));
        Assert.Equal(12, parsed?.InstallationId);
        Assert.Equal(34, parsed?.RepositoryId);
        Assert.Equal(7, parsed?.PullNumber);
        Assert.Null(GitHubWebhook.Read("pull_request", Encoding.UTF8.GetBytes(unsupportedAction)));
        Assert.Null(GitHubWebhook.Read("issues", Encoding.UTF8.GetBytes("{}")));
    }
}
