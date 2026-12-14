using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevShield.Application;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace DevShield.Infrastructure.GitHub;

public sealed partial class GitHubGateway(IHttpClientFactory clients, IConfiguration configuration,
    IMemoryCache cache, TimeProvider time) : IGitHubGateway, IGitHubClaimGateway
{
    public const string ClientName = "DevShield.GitHub";
    private readonly SemaphoreSlim tokenLock = new(1, 1);
    private long retryAtUtcTicks;

    public string AuthorizationUrl(string state, string verifier) => AuthorizationUrl(state, verifier, Required("ClientId"));

    public string ClaimAuthorizationUrl(string state, string verifier)
    {
        var clientId = Required("AppClientId");
        _ = Required("AppClientSecret");
        return AuthorizationUrl(state, verifier, clientId);
    }

    private string AuthorizationUrl(string state, string verifier, string clientId) =>
        "https://github.com/login/oauth/authorize?" + Query(
            ("client_id", clientId), ("redirect_uri", CallbackUrl()), ("state", state),
            ("code_challenge", IntegrationSecrets.Challenge(verifier)), ("code_challenge_method", "S256"));

    public string InstallationUrl(string state) =>
        $"https://github.com/apps/{Uri.EscapeDataString(Required("AppSlug"))}/installations/new?{Query(("state", state))}";

    public Task<string?> ExchangeAsync(string code, string verifier, CancellationToken cancellationToken) =>
        ExchangeAsync(code, verifier, Required("ClientId"), Required("ClientSecret"), cancellationToken);

    public Task<string?> ExchangeClaimAsync(string code, string verifier, CancellationToken token) =>
        ExchangeAsync(code, verifier, Required("AppClientId"), Required("AppClientSecret"), token);

    private async Task<string?> ExchangeAsync(string code, string verifier, string clientId, string clientSecret,
        CancellationToken cancellationToken)
    {
        var response = await SendAsync(
            HttpMethod.Post, "https://github.com/login/oauth/access_token", null,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId, ["client_secret"] = clientSecret,
                ["redirect_uri"] = CallbackUrl(), ["code"] = code, ["code_verifier"] = verifier
            }), cancellationToken);
        using (response)
        {
            // GitHub can return HTTP 200 with an OAuth error. Never forward provider text.
            var result = await ReadAsync<OAuthToken>(response, cancellationToken);
            if (result.Error is null && !string.IsNullOrWhiteSpace(result.Token)) return result.Token;
            throw new GitHubExchangeException(result.Error switch
            {
                "incorrect_client_credentials" => GitHubExchangeFailure.Credentials,
                "redirect_uri_mismatch" => GitHubExchangeFailure.Callback,
                "bad_verification_code" => GitHubExchangeFailure.Code,
                "unverified_user_email" => GitHubExchangeFailure.Email,
                _ => GitHubExchangeFailure.Unknown
            });
        }
    }

    public Task<GitHubIdentity> IdentityAsync(string token, CancellationToken cancellationToken) =>
        GetAsync<GitHubIdentity>("user", token, cancellationToken);

    public async Task<GitHubInstallationInfo?> InstallationAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, ApiUrl($"app/installations/{id}"),
            await SignAppJwtAsync(cancellationToken), null, cancellationToken, allowNotFound: true);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            Invalidate(id);
            return null;
        }

        var installation = await ReadAsync<Installation>(response, cancellationToken);
        if (installation.Id != id || installation.AppId != AppId())
        {
            return null;
        }

        return new GitHubInstallationInfo(installation.Id, installation.AppId, installation.Account.Id,
            installation.Account.Login, installation.Account.Type, installation.SuspendedAt);
    }

    public async Task<bool> CanAdministerAsync(string token, GitHubIdentity user,
        GitHubInstallationInfo installation, CancellationToken cancellationToken)
    {
        if (installation.SuspendedAt is not null)
        {
            return false;
        }

        if (installation.AccountType == "User")
        {
            return installation.AccountId == user.Id;
        }

        if (installation.AccountType != "Organization")
        {
            return false;
        }

        using var response = await SendAsync(HttpMethod.Get,
            ApiUrl($"user/memberships/orgs/{Uri.EscapeDataString(installation.Login)}"), token,
            null, cancellationToken, allowNotFound: true);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        var membership = await ReadAsync<OrganizationMembership>(response, cancellationToken);
        return membership is { Role: "admin", State: "active" } &&
            membership.Organization.Id == installation.AccountId && membership.User.Id == user.Id;
    }

    public async Task<IReadOnlyList<GitHubRepositoryInfo>> RepositoriesAsync(
        long installationId, CancellationToken cancellationToken)
    {
        var token = await InstallationTokenAsync(installationId, cancellationToken);
        var repositories = new Dictionary<long, GitHubRepositoryInfo>();
        for (var page = 1; page <= 50; page++)
        {
            using var response = await SendAsync(HttpMethod.Get, ApiUrl($"installation/repositories?per_page=100&page={page}"),
                token, null, cancellationToken);
            foreach (var repository in (await ReadAsync<RepositoryPage>(response, cancellationToken)).Repositories)
            {
                repositories[repository.Id] = new GitHubRepositoryInfo(
                    repository.Id, repository.FullName, repository.DefaultBranch, repository.Private);
            }

            if (!HasNextPage(response))
            {
                return repositories.Values.ToArray();
            }
        }

        throw new GitHubUnavailableException("Installation repository listing exceeded the configured page limit.");
    }

    public async Task<IReadOnlyList<GitHubPullInfo>> OpenPullsAsync(long installation, long repository,
        CancellationToken cancellationToken)
    {
        var prefix = $"repositories/{repository}";
        var token = await IssueIntentTokenAsync(installation, repository, cancellationToken, includeActions: false);
        var result = new Dictionary<int, GitHubPullInfo>();
        for (var page = 1; page <= 10; page++)
        {
            using var response = await SendAsync(HttpMethod.Get,
                ApiUrl($"{prefix}/pulls?state=open&sort=created&direction=desc&per_page=50&page={page}"),
                token, null, cancellationToken);
            var rows = await ReadAsync<Pull[]>(response, cancellationToken);
            foreach (var row in rows)
            {
                if (row.Base.Repo?.Id != repository || row.Number <= 0 || string.IsNullOrWhiteSpace(row.Base.Sha)
                    || string.IsNullOrWhiteSpace(row.Head.Sha))
                    throw new GitHubUnavailableException("Invalid pull request metadata.");
                result[row.Number] = new GitHubPullInfo(row.Number, row.Title, row.State, row.Head.Repo?.Id,
                    row.Base.Sha, row.Head.Sha, row.Base.Ref, row.Draft, row.User?.Login, row.Head.Ref);
            }
            if (!HasNextPage(response)) return result.Values.ToArray();
        }
        throw new GitHubUnavailableException("Pull request sync exceeded the page limit.");
    }

    public async Task<GitHubPullInfo> PullAsync(long installationId, string fullName, int number,
        CancellationToken cancellationToken)
    {
        var names = fullName.Split('/');
        if (names.Length != 2)
        {
            throw new GitHubAuthorizationException();
        }

        var token = await InstallationTokenAsync(installationId, cancellationToken);
        var path = $"repos/{Uri.EscapeDataString(names[0])}/{Uri.EscapeDataString(names[1])}/pulls/{number}";
        var pull = await GetAsync<Pull>(path, token, cancellationToken);
        if (pull.Number != number || string.IsNullOrWhiteSpace(pull.Base.Sha) || string.IsNullOrWhiteSpace(pull.Head.Sha))
        {
            throw new GitHubUnavailableException("GitHub returned an invalid pull request.");
        }

        return new GitHubPullInfo(pull.Number, pull.Title, pull.State, pull.Head.Repo?.Id, pull.Base.Sha, pull.Head.Sha,
            pull.Base.Ref, pull.Draft, pull.User?.Login, pull.Head.Ref);
    }

    private sealed record InstallationPage(Installation[] Installations);

    public async Task<IReadOnlyList<ClaimableInstallation>> AccessibleInstallationsAsync(string userToken, CancellationToken token)
    {
        var appId = AppId();
        var result = new List<ClaimableInstallation>();
        for (var page = 1; page <= 50; page++)
        {
            using var response = await SendAsync(HttpMethod.Get, ApiUrl($"user/installations?per_page=100&page={page}"),
                userToken, null, token);
            var data = await ReadAsync<InstallationPage>(response, token);
            result.AddRange(data.Installations.Where(item => item.AppId == appId && item.SuspendedAt is null)
                .Select(item => new ClaimableInstallation(item.Id, item.Account.Login)));
            if (!HasNextPage(response)) return result;
        }
        throw new GitHubUnavailableException("Installation discovery exceeded the page limit.");
    }

    public void Invalidate(long installationId) => cache.Remove(TokenKey(installationId));

    private async Task<string> InstallationTokenAsync(long installationId, CancellationToken cancellationToken)
    {
        var key = TokenKey(installationId);
        if (cache.TryGetValue(key, out string? token) && token is not null)
        {
            return token;
        }

        await tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (cache.TryGetValue(key, out token) && token is not null)
            {
                return token;
            }

            using var response = await SendAsync(HttpMethod.Post, ApiUrl($"app/installations/{installationId}/access_tokens"),
                await SignAppJwtAsync(cancellationToken), JsonContent.Create(new { }), cancellationToken);
            var result = await ReadAsync<InstallationToken>(response, cancellationToken);
            var lifetime = result.ExpiresAt - time.GetUtcNow() - TimeSpan.FromMinutes(2);
            if (string.IsNullOrWhiteSpace(result.Token) || lifetime <= TimeSpan.Zero)
            {
                throw new GitHubUnavailableException("GitHub returned an invalid installation token.");
            }

            cache.Set(key, result.Token, lifetime);
            return result.Token;
        }
        finally
        {
            tokenLock.Release();
        }
    }

    private async Task<string> SignAppJwtAsync(CancellationToken cancellationToken)
    {
        var pem = configuration["GitHub:PrivateKey"];
        if (string.IsNullOrWhiteSpace(pem))
        {
            pem = await File.ReadAllTextAsync(Required("PrivateKeyPath"), cancellationToken);
        }

        using var rsa = RSA.Create();
        rsa.ImportFromPem(pem.Replace("\\n", "\n", StringComparison.Ordinal));
        var now = time.GetUtcNow();
        var header = Base64Url(Encoding.UTF8.GetBytes("""{"alg":"RS256","typ":"JWT"}"""));
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iat = now.AddSeconds(-60).ToUnixTimeSeconds(),
            exp = now.AddMinutes(8).ToUnixTimeSeconds(),
            iss = AppId()
        }));
        var input = $"{header}.{payload}";
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{input}.{Base64Url(signature)}";
    }

    private async Task<T> GetAsync<T>(string path, string token, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, ApiUrl(path), token, null, cancellationToken);
        return await ReadAsync<T>(response, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? token,
        HttpContent? content, CancellationToken cancellationToken, bool allowNotFound = false)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        var now = time.GetUtcNow();
        var retryAt = Interlocked.Read(ref retryAtUtcTicks);
        if (retryAt > now.UtcTicks)
        {
            throw new GitHubUnavailableException("GitHub rate limit is active.", TimeSpan.FromTicks(retryAt - now.UtcTicks));
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(url.StartsWith("https://api.github.com/",
            StringComparison.Ordinal) ? "application/vnd.github+json" : "application/json"));
        request.Headers.UserAgent.ParseAdd("DevShield/1.0");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var client = clients.CreateClient(ClientName);
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new GitHubUnavailableException("GitHub request failed.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GitHubUnavailableException("GitHub request timed out.");
        }

        if (response.IsSuccessStatusCode || (allowNotFound && response.StatusCode == HttpStatusCode.NotFound))
        {
            return response;
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests ||
                response.StatusCode == HttpStatusCode.Forbidden &&
                (response.Headers.RetryAfter is not null || Header(response, "X-RateLimit-Remaining") == "0"))
            {
                var deadline = response.Headers.RetryAfter?.Date;
                if (deadline is null && long.TryParse(Header(response, "X-RateLimit-Reset"), out var reset) &&
                    reset is > 0 and < 253402300799L)
                {
                    deadline = DateTimeOffset.FromUnixTimeSeconds(reset);
                }

                var delay = response.Headers.RetryAfter?.Delta ?? (deadline - now) ?? TimeSpan.FromMinutes(1);
                if (delay < TimeSpan.FromSeconds(1))
                {
                    delay = TimeSpan.FromSeconds(1);
                }

                Interlocked.Exchange(ref retryAtUtcTicks, now.Add(delay).UtcTicks);
                throw new GitHubUnavailableException("GitHub rate limit is active.", delay);
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            {
                throw new GitHubAuthorizationException();
            }

            throw new GitHubUnavailableException("GitHub returned an unsuccessful response.");
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new GitHubUnavailableException("GitHub returned an empty response.");
        }
        catch (JsonException)
        {
            throw new GitHubUnavailableException("GitHub returned an invalid response.");
        }
    }

    private string Required(string key) => configuration[$"GitHub:{key}"] is { Length: > 0 } value
        ? value : throw new MissingGitHubSettingException(key);

    private long AppId() => long.TryParse(Required("AppId"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
        && id > 0 ? id : throw new GitHubUnavailableException("GitHub App ID is invalid.");

    private string CallbackUrl() => Required("PublicOrigin").TrimEnd('/') + "/api/v1/auth/github/callback";
    private static string ApiUrl(string path) => "https://api.github.com/" + path;
    private static string TokenKey(long id) => $"github-installation:{id}";
    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
    private static bool HasNextPage(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Link", out var values) &&
        values.Any(value => value.Split(',').Any(link => link.Contains("rel=\"next\"", StringComparison.Ordinal)));
    private static string Query(params (string Key, string Value)[] values) =>
        string.Join("&", values.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));
    private static string Base64Url(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record OAuthToken([property: JsonPropertyName("access_token")] string? Token, string? Error);
    private sealed record InstallationToken(string Token, [property: JsonPropertyName("expires_at")] DateTimeOffset ExpiresAt);
    private sealed record Account(long Id, string Login, string Type);
    private sealed record Installation(long Id, [property: JsonPropertyName("app_id")] long AppId, Account Account,
        [property: JsonPropertyName("suspended_at")] DateTimeOffset? SuspendedAt);
    private sealed record OrganizationMembership(string State, string Role, Account Organization, Account User);
    private sealed record RepositoryPage(List<RepositoryItem> Repositories);
    private sealed record RepositoryItem(long Id, [property: JsonPropertyName("full_name")] string FullName,
        [property: JsonPropertyName("default_branch")] string DefaultBranch, bool Private);
    private sealed record Pull(int Number, string Title, string State, PullRef Base, PullRef Head, bool Draft, Account? User);
    private sealed record PullRef(string Sha, Account? Repo, string? Ref);
}
