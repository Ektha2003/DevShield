using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using DevShield.Application;
using DevShield.Application.Pipeline;

namespace DevShield.Infrastructure.GitHub;

public sealed partial class GitHubGateway : IPipelineCheckGateway
{
    public const string PipelineCheckName = "DevShield";

    public async Task<long> PublishAsync(PipelineCheck check, CancellationToken token)
    {
        ValidateSha(check.HeadSha);
        var prefix = IntentPrefix(check.FullName);
        using var issued = await SendAsync(HttpMethod.Post, ApiUrl($"app/installations/{check.InstallationId}/access_tokens"),
            await SignAppJwtAsync(token), JsonContent.Create(new
            {
                repository_ids = new[] { check.RepositoryId }, permissions = new { checks = "write" }
            }), token);
        var credential = await ReadAsync<InstallationToken>(issued, token);
        if (string.IsNullOrWhiteSpace(credential.Token) || credential.ExpiresAt <= time.GetUtcNow())
        {
            throw new GitHubUnavailableException("GitHub returned an invalid Check Run credential.");
        }

        RemoteCheck? current = null;
        if (check.KnownId is long id)
        {
            using var lookup = await SendAsync(HttpMethod.Get, ApiUrl($"{prefix}/check-runs/{id}"),
                credential.Token, null, token, allowNotFound: true);
            if (lookup.StatusCode != HttpStatusCode.NotFound)
            {
                current = await ReadAsync<RemoteCheck>(lookup, token);
                if (current.Id != id)
                {
                    throw new GitHubUnavailableException("GitHub returned an unexpected Check Run ID.");
                }
                if (!OwnsCheck(current, check))
                {
                    // Only a persisted ID may carry a pending check forward. Older
                    // releases used the head alone as the external ID.
                    var legacy = $"devshield:{check.RepositoryId}:{check.HeadSha}";
                    if (check.PreviousExternalId is null ||
                        !(OwnsCheck(current, check with { ExternalId = check.PreviousExternalId }) ||
                          OwnsCheck(current, check with { ExternalId = legacy })))
                    {
                        throw new GitHubUnavailableException("Stored Check Run identity does not match this head.");
                    }
                    if (current.Status == "completed" || current.Conclusion is not null)
                    {
                        current = null;
                    }
                }
            }
        }

        if (current is null)
        {
            for (var page = 1; page <= 5; page++)
            {
                using var response = await SendAsync(HttpMethod.Get, ApiUrl(
                    $"{prefix}/commits/{check.HeadSha}/check-runs?check_name=DevShield&filter=all&per_page=100&page={page}"),
                    credential.Token, null, token);
                var result = await ReadAsync<CheckPage>(response, token);
                foreach (var candidate in result.Checks.Where(candidate => OwnsCheck(candidate, check)))
                {
                    if (current is not null && current.Id != candidate.Id)
                    {
                        throw new GitHubUnavailableException("GitHub returned ambiguous DevShield Check Runs.");
                    }

                    current = candidate;
                }

                if (!HasNextPage(response))
                {
                    break;
                }

                if (page == 5)
                {
                    throw new GitHubUnavailableException("GitHub Check Run reconciliation exceeded the page limit.");
                }
            }
        }

        // A successful probe after an ambiguous write keeps retries from duplicating annotations.
        if (current is not null && OwnsCheck(current, check) && current.Status == check.Status && current.Conclusion == check.Conclusion &&
            current.DetailsUrl == check.ReportUrl && current.Output?.Summary == check.Summary)
        {
            return current.Id;
        }

        var body = new Dictionary<string, object>
        {
            ["name"] = PipelineCheckName, ["details_url"] = check.ReportUrl, ["external_id"] = check.ExternalId,
            ["status"] = check.Status,
            ["output"] = new
            {
                title = check.Conclusion is null ? "DevShield analysis in progress" : "DevShield pull request analysis",
                summary = check.Summary,
                annotations = check.Annotations.Take(20).Select(item => new
                {
                    path = item.Path, start_line = item.Line, end_line = item.Line,
                    annotation_level = item.Level, message = item.Message
                })
            }
        };

        if (check.Conclusion is { } conclusion)
        {
            body["conclusion"] = conclusion;
        }

        if (current is null)
        {
            body["head_sha"] = check.HeadSha;
        }

        using var resultResponse = await SendAsync(current is null ? HttpMethod.Post : HttpMethod.Patch,
            ApiUrl(current is null ? $"{prefix}/check-runs" : $"{prefix}/check-runs/{current.Id}"),
            credential.Token, JsonContent.Create(body), token);
        var resultCheck = await ReadAsync<RemoteCheck>(resultResponse, token);
        if (!OwnsCheck(resultCheck, check) || resultCheck.Id <= 0 ||
            (current is not null && current.Id != resultCheck.Id) || resultCheck.Status != check.Status ||
            resultCheck.Conclusion != check.Conclusion || resultCheck.DetailsUrl != check.ReportUrl)
        {
            throw new GitHubUnavailableException("GitHub returned an invalid DevShield Check Run.");
        }

        return resultCheck.Id;
    }

    private bool OwnsCheck(RemoteCheck value, PipelineCheck expected) => value.Name == PipelineCheckName &&
        value.App?.Id == AppId() && value.HeadSha == expected.HeadSha && value.ExternalId == expected.ExternalId;

    private sealed record CheckPage([property: JsonPropertyName("check_runs")] RemoteCheck[] Checks);
    private sealed record RemoteCheck(long Id, string Name, string Status, string? Conclusion,
        [property: JsonPropertyName("external_id")] string? ExternalId,
        [property: JsonPropertyName("head_sha")] string HeadSha,
        [property: JsonPropertyName("details_url")] string? DetailsUrl, Account? App, CheckOutput? Output);
    private sealed record CheckOutput(string? Summary);
}
