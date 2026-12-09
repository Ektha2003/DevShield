using System.Net;
using System.Text.Json.Serialization;
using DevShield.Application.Pipeline;

namespace DevShield.Infrastructure.GitHub;

public sealed partial class GitHubGateway
{
    private async Task<ApprovedArtifact?> ReadApprovedArtifactAsync(string prefix, string token, long repository,
        string head, IntentWorkflowRun run, IntentTestJob job, string prefixName, CancellationToken cancellationToken)
    {
        var name = $"{prefixName}-{run.Attempt}";
        var matches = new List<ActionsArtifact>();
        for (var page = 1; page <= 5; page++)
        {
            using var response = await SendAsync(HttpMethod.Get, ApiUrl(
                $"{prefix}/actions/runs/{run.Id}/artifacts?per_page=100&page={page}"), token, null, cancellationToken);
            var result = await ReadAsync<ArtifactPage>(response, cancellationToken);
            matches.AddRange(result.Artifacts.Where(item => item.Name == name && !item.Expired &&
                item.Size is > 0 and <= RegressionArtifactReader.MaxArchiveBytes &&
                item.Workflow is { } workflow && workflow.Id == run.Id && workflow.RepositoryId == repository &&
                workflow.HeadRepositoryId == repository && workflow.HeadSha == head));
            if (!HasNextPage(response))
            {
                break;
            }

            if (page == 5)
            {
                return null;
            }
        }

        if (matches.Count != 1 || matches[0].Digest is null || matches[0].Id <= 0)
        {
            return null;
        }

        var selected = matches[0];
        using var client = clients.CreateClient(ClientName);
        using var redirectRequest = new HttpRequestMessage(HttpMethod.Get,
            ApiUrl($"{prefix}/actions/artifacts/{selected.Id}/zip"));
        redirectRequest.Headers.Authorization = new("Bearer", token);
        redirectRequest.Headers.UserAgent.ParseAdd("DevShield/1.0");
        redirectRequest.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        try
        {
            using var redirect = await client.SendAsync(redirectRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (redirect.StatusCode != HttpStatusCode.Found ||
                !RegressionArtifactReader.PermittedLocation(redirect.Headers.Location))
            {
                return null;
            }

            using var download = new HttpRequestMessage(HttpMethod.Get, redirect.Headers.Location);
            using var response = await client.SendAsync(download, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > RegressionArtifactReader.MaxArchiveBytes)
            {
                return null;
            }

            using var archive = new MemoryStream();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
            {
                if (archive.Length + read > RegressionArtifactReader.MaxArchiveBytes)
                {
                    return null;
                }

                archive.Write(buffer, 0, read);
            }

            return RegressionArtifactReader.Verify(archive.ToArray(), selected.Id, selected.Digest, run.Id,
                run.Attempt, job.Name, head);
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private sealed record ArtifactPage(ActionsArtifact[] Artifacts);
    private sealed record ActionsArtifact(long Id, string Name, bool Expired, string? Digest,
        [property: JsonPropertyName("size_in_bytes")] long Size,
        [property: JsonPropertyName("workflow_run")] ArtifactRun? Workflow);
    private sealed record ArtifactRun(long Id, [property: JsonPropertyName("repository_id")] long RepositoryId,
        [property: JsonPropertyName("head_repository_id")] long HeadRepositoryId,
        [property: JsonPropertyName("head_sha")] string HeadSha);
}
