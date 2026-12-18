using System.Collections.Concurrent;
using DevShield.Analysis.IntentLock;
using DevShield.Analysis.Scanning;
using DevShield.Application;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Application.Pipeline;
using DevShield.Application.Scanning;
using DevShield.Domain;
using DevShield.Infrastructure;
using DevShield.Infrastructure.CodeRipple;
using DevShield.Infrastructure.IntentLock;
using DevShield.Infrastructure.Pipeline;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DevShield.IntegrationTests;

public sealed class UnifiedPipelineTests
{
    private static readonly string Base = new('a', 40);
    private static readonly string Head = new('b', 40);
    private static readonly string Next = new('c', 40);
    private static readonly TestSelector Required = new(17, ".github/workflows/regression.yml", new string('f', 64),
        "Regression", "regression-report");

    [PostgreSqlFact]
    public async Task LinkingAndApprovingDraftAutomaticallyPublishesCombinedEvidenceForReviewedHead()
    {
        await using var fixture = await Fixture.CreateAsync(seedIntent: false);
        await using var scope = fixture.CreateScope();
        var db = scope.Database;
        var repo = (await db.Repositories.SingleAsync()).Id;
        var catalog = scope.Scope.ServiceProvider.GetRequiredService<IRepositoryCatalogService>();
        var review = new IntentDiscoveryService(db, fixture.Remote, fixture.Remote, fixture.Remote);
        var policies = new IntentPolicyService(db, catalog, new IntentRunQueue(db, catalog, fixture.Clock),
            fixture.Clock, review, scope.Queue);
        var draft = (await policies.WriteIntentAsync(fixture.Owner, fixture.Workspace, repo, null,
            new WriteIntent("Checkout feedback", "Limit the change to the web client.", "main",
                new IntentDefinition(["web/Checkout.js"], ["openapi.json"])), default))!;
        Assert.Null(draft.PullRequestId);
        var linked = (await policies.LinkAsync(fixture.Owner, fixture.Workspace, draft.Id, fixture.Pull, default))!;
        Assert.Equal(2, linked.Version);
        Assert.Equal(fixture.Pull, linked.PullRequestId);
        Assert.Equal(IntentStatus.Draft, linked.Status);

        fixture.Remote.CurrentHead = Next;
        await Assert.ThrowsAsync<IntentConflictException>(() => policies.ChangeStatusAsync(
            fixture.Owner, fixture.Workspace, linked.Id, IntentStatus.Active, default));
        Assert.Empty(await scope.Processor.DueAsync(default));
        Assert.Empty(fixture.Remote.Checks);

        fixture.Remote.CurrentHead = Head;
        var active = (await policies.ChangeStatusAsync(fixture.Owner, fixture.Workspace, linked.Id,
            IntentStatus.Active, default))!;
        Assert.Equal(IntentStatus.Active, active.Status);
        Assert.Equal(fixture.Owner, active.ApprovedBy);
        await using var worker = fixture.CreateScope();
        var id = Assert.Single(await worker.Processor.DueAsync(default));
        await worker.Processor.ProcessAsync(id, default);
        var report = (await Result(worker, fixture, id))!;
        Assert.Equal(linked.Id, report.IntentVersionId);
        Assert.Equal(Base, report.BaseSha);
        Assert.Equal(Head, report.HeadSha);
        Assert.Equal(AnalysisStatus.Completed, report.Status);
        Assert.Equal("Published", report.CheckState);
        var findings = (await worker.Queries.FindingsAsync(fixture.Owner, fixture.Workspace, id, null, 20, default))!.Items;
        Assert.Contains(findings, f => f.Engine == "IntentLock" && f.Rule == "intent:scope" && f.DetectionStatus == "Confirmed");
        Assert.Contains(findings, f => f.Engine == "CodeRipple" && f.Rule == "api:EndpointRemoved");
        Assert.Collection(fixture.Remote.Checks,
            start => Assert.Equal("in_progress", start.Status),
            final =>
            {
                Assert.Equal("completed", final.Status);
                Assert.Equal("failure", final.Conclusion);
                Assert.Equal(Head, final.HeadSha);
                Assert.Contains($"/app/analyses/{id}", final.ReportUrl);
            });
    }

    [PostgreSqlFact]
    public async Task ConcurrentRequestsShareARunAndPublishConfirmedAndAdvisoryEvidence()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var one = fixture.CreateScope();
        await using var two = fixture.CreateScope();
        var requests = await Task.WhenAll(Request(fixture, one), Request(fixture, two));
        var queued = requests[0]!;
        Assert.Equal(queued.Id, requests[1]!.Id);
        await Task.WhenAll(one.Processor.ProcessAsync(queued.Id, default), two.Processor.ProcessAsync(queued.Id, default));

        var run = (await Result(one, fixture, queued.Id))!;
        Assert.False(string.IsNullOrEmpty(run.RepositoryFullName));
        Assert.True(run.PullRequestNumber > 0);
        Assert.False(string.IsNullOrEmpty(run.PullRequestTitle));
        Assert.Equal(AnalysisStatus.Completed, run.Status);
        Assert.Equal(RiskLevel.High, run.RiskLevel);
        Assert.True(run.Summary!.Risk.RequiredVerificationComplete);
        Assert.False(run.Summary.Risk.RequiredVerificationPassed);
        Assert.Equal("Passed", run.Summary.RegressionStatus);
        Assert.Equal(CheckConclusion.Failure, run.CheckConclusion);
        Assert.Equal(1, fixture.Remote.Compared);
        Assert.Equal(2, fixture.Remote.Checks.Count);
        Assert.Equal("in_progress", fixture.Remote.Checks.First().Status);
        var final = fixture.Remote.Checks.Last();
        Assert.Equal("failure", final.Conclusion);
        Assert.Equal(911, final.KnownId);
        Assert.Equal(3, Assert.Single(final.Annotations).Line);
        Assert.Contains($"/app/analyses/{queued.Id}?workspaceId=", final.ReportUrl);
        Assert.Equal(100, fixture.Remote.Progress.Last().Progress);

        var findings = (await one.Queries.FindingsAsync(fixture.Owner, fixture.Workspace, run.Id, null, 20, default))!.Items;
        Assert.Contains(findings, item => item.Engine == "IntentLock" && item.Rule == "intent:scope");
        Assert.Contains(findings, item => item.Engine == "CodeRipple" && item.Rule == "api:EndpointRemoved");
        var tests = (await one.Queries.RegressionAsync(fixture.Owner, fixture.Workspace, run.Id, default))!;
        Assert.Equal("pass", Assert.Single(tests.Required).Status);
        Assert.Equal(21, Assert.Single(tests.Verified).Artifact!.Id);
        Assert.Null(await one.Queries.GetAsync(fixture.Owner, Guid.NewGuid(), run.Id, default));
        Assert.Equal(1, (await one.Queries.SummaryAsync(fixture.Owner, fixture.Workspace, default))!.High);
        Assert.Equal(1, (await one.Queries.TrendsAsync(fixture.Owner, fixture.Workspace, 2, default))![^1].High);
    }

    [PostgreSqlFact]
    public async Task SupersededAndCancelledWorkersCannotPersistOrPublishTheirLateResult()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var one = fixture.CreateScope();
        await using var two = fixture.CreateScope();
        var old = (await Request(fixture, one))!;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Remote.PauseComparison = gate;
        var oldWork = one.Processor.ProcessAsync(old.Id, default);
        await fixture.Remote.ComparisonEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));

        await two.Database.PullRequests.Where(pull => pull.Id == fixture.Pull)
            .ExecuteUpdateAsync(update => update.SetProperty(pull => pull.HeadSha, Next));
        fixture.Remote.CurrentHead = Next;
        var current = (await Request(fixture, two))!;
        Assert.NotEqual(old.Id, current.Id);
        fixture.Remote.PauseComparison = null;
        gate.SetResult();
        await oldWork;
        Assert.NotNull((await Result(one, fixture, old.Id))!.SupersededAtUtc);
        Assert.DoesNotContain(fixture.Remote.Checks, check => check.HeadSha == Head && check.Status == "completed");
        Assert.Empty((await one.Queries.FindingsAsync(fixture.Owner, fixture.Workspace, old.Id, null, 20, default))!.Items);

        var cancelled = (await two.Queue.CancelAsync(fixture.Owner, fixture.Workspace, current.Id, default))!;
        Assert.Equal(AnalysisStatus.Cancelled, cancelled.Status);
        await two.Publisher.PublishAsync(current.Id, default);
        Assert.Equal("cancelled", fixture.Remote.Checks.Last().Conclusion);
        Assert.Equal(Next, fixture.Remote.Checks.Last().HeadSha);
        var retry = (await two.Queue.RequestAsync(fixture.Owner, fixture.Workspace, fixture.Pull, default, current.Id))!;
        Assert.NotEqual(current.Id, retry.Id);
        Assert.Equal(AnalysisStatus.Queued, retry.Status);
        var visible = await two.Queries.ListAsync(fixture.Owner, fixture.Workspace, null, null, 10, default);
        Assert.DoesNotContain(visible.Items, item => item.Id == old.Id);
        Assert.All(visible.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.RepositoryFullName)));
        var first = await two.Queries.ListAsync(fixture.Owner, fixture.Workspace, null, null, 1, default, includeSuperseded: true);
        Assert.Equal(retry.Id, Assert.Single(first.Items).Id);
        var rest = await two.Queries.ListAsync(fixture.Owner, fixture.Workspace, null, first.NextCursor, 2, default, includeSuperseded: true);
        Assert.Equal([current.Id, old.Id], rest.Items.Select(item => item.Id));
        Assert.Null(rest.NextCursor);
    }

    [PostgreSqlFact]
    public async Task PartialResultsSurviveGitHubFailureAndCheckPublicationRetries()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var scope = fixture.CreateScope();
        fixture.Remote.CompareFailures = 1;
        fixture.Remote.FailFinalCheck = true;
        fixture.Remote.Partial = true;
        fixture.Remote.Proof = new TestProof("unknown", "No eligible workflow result.");
        var queued = (await Request(fixture, scope))!;
        await scope.Processor.ProcessAsync(queued.Id, default);
        Assert.Equal(AnalysisStatus.Queued, (await Result(scope, fixture, queued.Id))!.Status);
        Assert.Empty(await scope.Processor.DueAsync(default));
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        await scope.Processor.ProcessAsync(queued.Id, default);

        var complete = (await Result(scope, fixture, queued.Id))!;
        Assert.Equal(AnalysisStatus.Partial, complete.Status);
        Assert.False(complete.Summary!.Risk.RequiredVerificationComplete);
        Assert.Equal("Retry", complete.CheckState);
        Assert.Empty(await scope.Publisher.DueAsync(default));
        var tests = (await scope.Queries.RegressionAsync(fixture.Owner, fixture.Workspace, queued.Id, default))!;
        Assert.Equal("unknown", Assert.Single(tests.Required).Status);
        Assert.Empty(tests.Verified);
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        fixture.Remote.FailFinalCheck = false;
        Assert.Equal(queued.Id, Assert.Single(await scope.Publisher.DueAsync(default)));
        await scope.Publisher.PublishAsync(queued.Id, default);
        Assert.Equal("Published", (await Result(scope, fixture, queued.Id))!.CheckState);
        Assert.Contains("Required verification incomplete", fixture.Remote.Checks.Last().Summary);
        Assert.Equal("failure", fixture.Remote.Checks.Last().Conclusion);
    }

    [PostgreSqlFact]
    public async Task PendingWorkflowKeepsCheckOpenAndCachedCoverageRetainsReasons()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var scope = fixture.CreateScope();
        await scope.Database.RepositoryScans.ExecuteUpdateAsync(update => update
            .SetProperty(s => s.Status, ScanStatus.Partial)
            .SetProperty(s => s.CoverageJson, """{"limitations":["csharp-unresolved-invocations"]}"""));
        fixture.Remote.WithinScope = true;
        fixture.Remote.Proof = new TestProof("pending", "Workflow running.", 18, 1);
        var initial = (await Request(fixture, scope))!;
        await scope.Processor.ProcessAsync(initial.Id, default);
        var report = (await Result(scope, fixture, initial.Id))!;
        Assert.Equal("Pending", report.Summary!.RegressionStatus);
        Assert.Equal("in_progress", fixture.Remote.Checks.Last().Status);
        Assert.Null(fixture.Remote.Checks.Last().Conclusion);
        Assert.Contains("Base:csharp-unresolved-invocations", report.Summary.Coverage);
        Assert.Contains("Head:csharp-unresolved-invocations", report.Summary.Coverage);
        Assert.DoesNotContain("Head-graph-partial", report.Summary.Coverage);
    }

    [PostgreSqlFact]
    public async Task UnconfiguredTestsStaySeparateFromPolicyVerdict()
    {
        await using var fixture = await Fixture.CreateAsync(configureTests: false);
        await using var scope = fixture.CreateScope();
        var queued = (await Request(fixture, scope))!;
        await scope.Processor.ProcessAsync(queued.Id, default);
        var run = (await Result(scope, fixture, queued.Id))!;
        Assert.Equal("Not configured", run.Summary!.RegressionStatus);
        Assert.Contains("Trusted tests Not configured", fixture.Remote.Checks.Last().Summary);
    }

    [PostgreSqlFact]
    public async Task RetryingACompletedAnalysisOnTheSameHeadStartsAFreshCheck()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var scope = fixture.CreateScope();
        var first = (await Request(fixture, scope))!;
        await scope.Processor.ProcessAsync(first.Id, default);
        var retry = (await scope.Queue.RequestAsync(fixture.Owner, fixture.Workspace, fixture.Pull, default, first.Id))!;
        await scope.Processor.ProcessAsync(retry.Id, default);
        var checks = fixture.Remote.Checks.ToArray();
        Assert.Equal(4, checks.Length);
        Assert.Equal(checks[1].HeadSha, checks[2].HeadSha);
        Assert.NotEqual(checks[1].ExternalId, checks[2].ExternalId);
        Assert.Null(checks[2].KnownId);
        Assert.Null(checks[2].Conclusion);
        Assert.Equal("in_progress", checks[2].Status);
        Assert.Equal(checks[2].ExternalId, checks[3].ExternalId);
        Assert.Equal("completed", checks[3].Status);
        Assert.Equal(911, checks[3].KnownId);
        Assert.Contains(retry.Id.ToString(), checks[3].ReportUrl);
    }

    [PostgreSqlFact]
    public async Task RemoteHeadChangePreventsPublicationBeforeWebhookProjection()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var scope = fixture.CreateScope();
        var queued = (await Request(fixture, scope))!;
        fixture.Remote.CurrentHead = Next;
        await scope.Processor.ProcessAsync(queued.Id, default);
        var run = (await Result(scope, fixture, queued.Id))!;
        Assert.Equal("Superseded", run.CheckState);
        Assert.Equal(AnalysisStatus.Cancelled, run.Status);
        Assert.Empty(fixture.Remote.Checks);
    }

    [PostgreSqlFact]
    public async Task PilotPublishesOnlyTheSelectedWorkspaceConnectionEvenWithTheGlobalDefaultOff()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var scope = fixture.CreateScope(checks: false);
        var queued = (await Request(fixture, scope))!;
        var pilot = queued.RepositoryId.ToString();
        await using var worker = fixture.CreateScope(checks: false, pilot: pilot);
        await worker.Processor.ProcessAsync(queued.Id, default);
        Assert.Equal("Published", (await Result(worker, fixture, queued.Id))!.CheckState);
        Assert.Equal(new[] { "in_progress", "completed" }, fixture.Remote.Checks.Select(check => check.Status));

        // Same upstream number and SHA, different workspace and connection.
        await using var other = await Fixture.CreateAsync();
        await using var excluded = other.CreateScope(checks: true, pilot: pilot);
        var id = (await Request(other, excluded))!.Id;
        await excluded.Processor.ProcessAsync(id, default);
        Assert.Equal("Disabled", (await Result(excluded, other, id))!.CheckState);
        Assert.False(await excluded.Publisher.PublishOnceAsync(id, 501, 1, Base, Head, default));
        Assert.Empty(other.Remote.Checks);
    }

    [PostgreSqlFact]
    public async Task InvalidPilotCannotFallBackToGlobalPublishing()
    {
        foreach (var invalid in new[] { "", "501", "fixture/shop", Guid.Empty.ToString() })
        {
            await using var fixture = await Fixture.CreateAsync();
            await using var worker = fixture.CreateScope(checks: true, pilot: invalid);
            var id = (await Request(fixture, worker))!.Id;
            await worker.Processor.ProcessAsync(id, default);
            Assert.Equal("Disabled", (await Result(worker, fixture, id))!.CheckState);
            Assert.Empty(fixture.Remote.Checks);
        }
    }

    [PostgreSqlFact]
    public async Task OneTimePublicationRejectsReportsWithoutApprovedIntent()
    {
        await using var fixture = await Fixture.CreateAsync(seedIntent: false);
        await using var worker = fixture.CreateScope(checks: false);
        var id = (await Request(fixture, worker))!.Id;
        await worker.Processor.ProcessAsync(id, default);
        Assert.Equal("Disabled", (await Result(worker, fixture, id))!.CheckState);
        await using var command = fixture.CreateScope(checks: true);
        Assert.False(await command.Publisher.PublishOnceAsync(id, 501, 1, Base, Head, default));
        Assert.Empty(fixture.Remote.Checks);
    }

    [PostgreSqlFact]
    public async Task OneTimePublicationRequiresExactCurrentApprovedReportAndDoesNotEnableOtherChecks()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var worker = fixture.CreateScope(checks: false);
        var id = (await Request(fixture, worker))!.Id;
        await worker.Processor.ProcessAsync(id, default);
        Assert.Equal("Disabled", (await Result(worker, fixture, id))!.CheckState);
        Assert.False(await worker.Publisher.PublishOnceAsync(id, 501, 1, Base, Head, default));
        await using var command = fixture.CreateScope(checks: true);
        var publisher = command.Publisher;
        Assert.False(await publisher.PublishOnceAsync(Guid.NewGuid(), 501, 1, Base, Head, default));
        Assert.False(await publisher.PublishOnceAsync(id, 502, 1, Base, Head, default));
        Assert.False(await publisher.PublishOnceAsync(id, 501, 2, Base, Head, default));
        Assert.False(await publisher.PublishOnceAsync(id, 501, 1, Next, Head, default));
        Assert.False(await publisher.PublishOnceAsync(id, 501, 1, Base, Next, default));
        fixture.Remote.CurrentHead = Next;
        Assert.False(await publisher.PublishOnceAsync(id, 501, 1, Base, Head, default));
        Assert.Empty(fixture.Remote.Checks);
        fixture.Remote.CurrentHead = Head;
        Assert.True(await publisher.PublishOnceAsync(id, 501, 1, Base, Head, default));
        Assert.False(await publisher.PublishOnceAsync(id, 501, 1, Base, Head, default));
        Assert.Equal("completed", Assert.Single(fixture.Remote.Checks).Status);
        Assert.Equal("Published", (await Result(worker, fixture, id))!.CheckState);
    }

    private static Task<PipelineReport?> Request(Fixture fixture, Services scope) =>
        scope.Queue.RequestAsync(fixture.Owner, fixture.Workspace, fixture.Pull, default);

    private static Task<PipelineReport?> Result(Services services, Fixture fixture, Guid id) =>
        services.Queries.GetAsync(fixture.Owner, fixture.Workspace, id, default);

    private sealed class Fixture(ServiceProvider container, Guid workspace, Guid owner, Guid pull)
        : IAsyncDisposable
    {
        public Guid Owner { get; } = owner;
        public Guid Workspace { get; } = workspace;
        public Guid Pull { get; } = pull;
        public Clock Clock { get; } = new();
        public RemoteFixture Remote { get; } = new();

        public static async Task<Fixture> CreateAsync(bool configureTests = true, bool seedIntent = true)
        {
            var connection = await PostgreSqlFoundationTests.CreateIsolatedSchemaAsync();
            await using var database = PostgreSqlFoundationTests.CreateContext(connection);
            await database.Database.MigrateAsync();
            var workspace = new Workspace { Name = "Pipeline fixture" };
            var user = new User { GitHubUserId = 901, Login = "owner" };
            var installation = new GitHubInstallation
            {
                WorkspaceId = workspace.Id, GitHubInstallationId = 101, GitHubAccountId = 901, AccountLogin = "owner"
            };
            var repo = new Repository
            {
                WorkspaceId = workspace.Id, GitHubInstallationId = installation.Id, GitHubRepositoryId = 501,
                FullName = "fixture/shop", DefaultBranch = "main", Status = RepositoryStatus.Connected
            };
            var pull = new PullRequest
            {
                WorkspaceId = workspace.Id, RepositoryId = repo.Id, Number = 1, Title = "Modify checkout",
                BaseSha = Base, HeadSha = Head, BaseBranch = "main"
            };
            database.AddRange(workspace, user, installation, repo, pull, new WorkspaceMember
            {
                WorkspaceId = workspace.Id, UserId = user.Id, Role = WorkspaceRole.Owner
            });
            if (seedIntent) database.Add(new DevelopmentIntent
            {
                WorkspaceId = workspace.Id, RepositoryId = repo.Id, PullRequestId = pull.Id, IntentKey = Guid.NewGuid(),
                Title = "Checkout", Rationale = "Change checkout logic", TargetBranch = "main", Revision = 1,
                Status = IntentStatus.Active, AuthorUserId = user.Id, ApprovedByUserId = user.Id,
                ApprovedAtUtc = DateTimeOffset.UtcNow,
                DefinitionJson = System.Text.Json.JsonSerializer.Serialize(new IntentDefinition(["Web/**"],
                    RequiredTests: configureTests ? [Required] : []), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))
            });
            foreach (var sha in new[] { Base, Head })
            {
                var scan = new RepositoryScan
                {
                    WorkspaceId = workspace.Id, RepositoryId = repo.Id, CommitSha = sha, AnalyzerVersion = "fixture",
                    Status = ScanStatus.Completed
                };
                database.Add(scan);
                database.ApiContracts.Add(new ApiContract
                {
                    WorkspaceId = workspace.Id, RepositoryId = repo.Id, RepositoryScanId = scan.Id,
                    Format = "JSON", Path = "openapi.json", ContentHash = "fixture"
                });
                database.DependencyNodes.Add(new DependencyNode
                {
                    WorkspaceId = workspace.Id, RepositoryId = repo.Id, RepositoryScanId = scan.Id,
                    NodeKey = "shop", Kind = "Repository", Label = "shop"
                });
            }
            await database.SaveChangesAsync();
            return new Fixture(new ServiceCollection().AddDevShieldPersistence(connection).BuildServiceProvider(),
                workspace.Id, user.Id, pull.Id);
        }

        public Services CreateScope(bool checks = true, string? pilot = null)
        {
            var scope = container.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var catalog = scope.ServiceProvider.GetRequiredService<IRepositoryCatalogService>();
            var intent = new IntentRunQueue(database, catalog, Clock);
            var queue = new PipelineQueue(database, catalog, intent, new RiskPolicy(), Clock);
            var ripple = new RippleEngine(new RippleSnapshotReader(database, Remote, Remote, new ScanLimits(),
                new TypeScriptIndexer(null)), Remote);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["GitHub:PublicOrigin"] = "https://devshield.example.com",
                    ["Checks:Enabled"] = checks.ToString(),
                    ["Checks:AutomaticRepositoryId"] = pilot
                }).Build();
            var publisher = new PipelineCheckPublisher(database, Remote, Remote, configuration, Clock,
                NullLogger<PipelineCheckPublisher>.Instance);
            var processor = new PipelineProcessor(database, Remote, new IntentEvaluator(), ripple, queue, publisher,
                Remote, Clock, NullLogger<PipelineProcessor>.Instance);
            return new Services(scope, database, queue, processor, publisher, new PipelineQueries(database, Clock));
        }

        public ValueTask DisposeAsync() => container.DisposeAsync();
    }

    private sealed record Services(AsyncServiceScope Scope, ApplicationDbContext Database, PipelineQueue Queue,
        PipelineProcessor Processor, PipelineCheckPublisher Publisher, PipelineQueries Queries) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Scope.DisposeAsync();
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan delta) => now += delta;
    }

    private sealed class RemoteFixture : IGitHubGateway, IPipelineCheckGateway, IPipelineProgress,
        IIntentGitHubSource, ICodeRippleSource, IRepositoryScanSource, IIntentDiscovery
    {
        private int compared;
        public bool WithinScope { get; set; }
        public int Compared => compared;
        public string CurrentHead { get; set; } = Head;
        public ConcurrentQueue<PipelineCheck> Checks { get; } = new();
        public ConcurrentQueue<ReportProgress> Progress { get; } = new();
        public bool Partial { get; set; }
        public bool FailFinalCheck { get; set; }
        public int CompareFailures { get; set; }
        public TaskCompletionSource? PauseComparison { get; set; }
        public TaskCompletionSource ComparisonEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TestProof Proof { get; set; } = new("pass", "The job succeeded.", 18, 1, 19,
            new ApprovedArtifact(21, "sha256:" + new string('d', 64), 1, 1, 0, 0));

        public async Task<IntentWork> CompareAsync(long installationId, long repositoryId, string fullName, int number,
            string targetBase, string head, string? targetBranch, CancellationToken token)
        {
            Interlocked.Increment(ref compared);
            if (CompareFailures-- > 0)
            {
                throw new GitHubUnavailableException("Fixture provider unavailable.");
            }
            var gate = PauseComparison;
            ComparisonEntered.TrySetResult();
            if (gate is not null)
            {
                await gate.Task.WaitAsync(token);
            }

            return new IntentWork(targetBase, targetBase, head,
                [new ChangedPath(WithinScope ? "Web/details.md" : "openapi.json", null, "modified", "@@ -1 +3 @@\n-old\n+new")],
                !Partial && head == CurrentHead, head != CurrentHead ? "The pull request changed after this run was queued." :
                    Partial ? "Partial fixture snapshot." : null, RevisionUnavailable: head != CurrentHead);
        }

        public Task<IntentEvaluation> FetchEvidenceAsync(long installationId, long repositoryId, string fullName,
            IntentWork work, IntentInputs inputs, CancellationToken token) => Task.FromResult(new IntentEvaluation(work,
                inputs, new Dictionary<string, CheckedFile>(), new Dictionary<TestSelector, TestProof> { [Required] = Proof }));

        public Task<long> PublishAsync(PipelineCheck check, CancellationToken token)
        {
            if (FailFinalCheck && check.Status == "completed")
            {
                throw new GitHubUnavailableException("Fixture Check API unavailable.");
            }
            Checks.Enqueue(check);
            return Task.FromResult(check.HeadSha == Head ? 911L : 912L);
        }

        public Task PublishAsync(ReportProgress progress, CancellationToken token)
        {
            Progress.Enqueue(progress);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyDictionary<RippleArtifactPair, CheckedFile>> ReadPairsAsync(long installation, long repository,
            string fullName, IntentWork comparison, IReadOnlyList<RippleArtifactPair> paths, CancellationToken token) =>
            Task.FromResult<IReadOnlyDictionary<RippleArtifactPair, CheckedFile>>(paths.ToDictionary(pair => pair, _ =>
                new CheckedFile(new(ArtifactState.Present, """{"openapi":"3.0.3","paths":{"/checkout":{"post":{"responses":{"200":{}}}}}}"""),
                    new(ArtifactState.Present, """{"openapi":"3.0.3","paths":{}}"""))));

        public Task<IntentOptions> OptionsAsync(IntentRepository repo, CancellationToken token) => throw new NotSupportedException();
        public Task<IntentTree> TreeAsync(IntentRepository repo, string branch, CancellationToken token) => throw new NotSupportedException();
        public Task<WorkflowBaseline> WorkflowAsync(IntentRepository repo, string branch, long workflowId,
            CancellationToken token) => throw new NotSupportedException();
        public Task ValidateBaselineAsync(IntentRepository repo, string sha, IntentDefinition definition, CancellationToken token)
        {
            Assert.Equal(Base, sha);
            Assert.Equal(501, repo.Repository);
            return Task.CompletedTask;
        }
        public async Task<IReadOnlyList<GitHubPullInfo>> OpenPullsAsync(long installation, long repository,
            CancellationToken token) => [await PullAsync(installation, "fixture/shop", 1, token)];
        public Task<GitHubPullInfo> PullAsync(long installationId, string fullName, int number, CancellationToken token) =>
            Task.FromResult(new GitHubPullInfo(number, "Fixture", "open", 501, Base, CurrentHead, "main"));
        public Task<PinnedRepository> PinRevisionAsync(long installation, long repository, string commit, CancellationToken token) =>
            throw new InvalidOperationException("This fixture supplies a pinned scan.");
        public Task<PinnedRepository> PinAsync(long installation, long repository, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<SourceSnapshot> ReadAsync(long installation, PinnedRepository pin, ScanLimits limits, CancellationToken token) =>
            throw new NotSupportedException();
        public string AuthorizationUrl(string state, string verifier) => throw new NotSupportedException();
        public string InstallationUrl(string state) => throw new NotSupportedException();
        public Task<string?> ExchangeAsync(string code, string verifier, CancellationToken token) => throw new NotSupportedException();
        public Task<GitHubIdentity> IdentityAsync(string token, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<GitHubInstallationInfo?> InstallationAsync(long id, CancellationToken token) => throw new NotSupportedException();
        public Task<bool> CanAdministerAsync(string token, GitHubIdentity user, GitHubInstallationInfo install, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<GitHubRepositoryInfo>> RepositoriesAsync(long installationId, CancellationToken token) =>
            throw new NotSupportedException();
        public void Invalidate(long installationId) { }
    }
}
