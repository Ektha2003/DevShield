using DevShield.Application.IntentLock;
using DevShield.Domain;

namespace DevShield.Analysis.IntentLock;

public sealed class IntentEvaluator
{
    public IReadOnlyList<IntentFinding> Evaluate(IntentEvaluation evaluation, CancellationToken cancellationToken = default)
    {
        var work = evaluation.Work;
        var inputs = evaluation.Inputs;
        var findings = new List<IntentFinding>();
        if (!work.Complete)
        {
            findings.Add(Unknown("comparison:coverage", FindingSeverity.High, null, "The PR comparison is incomplete.",
                work.Limitation ?? "Incomplete file inventory.", "Re-run once the complete pinned comparison is available."));
        }

        if (inputs.Intent is null)
        {
            findings.Add(Unknown("intent:approval", FindingSeverity.High, null,
                inputs.BranchMismatch ? "The approved intent targets a different branch." : "No active approved intent applies.",
                "An approved revision for this PR and target branch was not available.",
                "Link and approve an intent revision for this pull request and target branch."));
        }

        var files = new List<(string Path, ChangedPath File)>();
        foreach (var file in work.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IntentValidation.CanonicalPath(file.Path) ||
                file.Status == "renamed" && !IntentValidation.CanonicalPath(file.PreviousPath))
            {
                findings.Add(Unknown("comparison:path", FindingSeverity.High, null,
                    "The comparison contains an unsupported path representation.", "GitHub path metadata was incomplete or ambiguous.",
                    "Review the affected Git paths and re-run with a canonical comparison."));
                continue;
            }

            files.Add((file.Path, file));
            if (file.Status == "renamed" && file.PreviousPath != file.Path)
            {
                files.Add((file.PreviousPath!, file));
            }
        }

        var distinctPaths = files.GroupBy(item => item.Path, StringComparer.Ordinal)
            .Select(group => group.First()).OrderBy(item => item.Path, StringComparer.Ordinal).ToArray();
        var severity = inputs.Intent?.Severity ?? new IntentSeverity();
        if (inputs.Intent is { } intent)
        {
            CheckAllowlist("intent:scope", intent.AllowedPaths, severity.ScopeViolation, distinctPaths, findings);
        }

        var repositoryAllowlist = inputs.Rules.Where(rule => rule.Spec.Type == ProtectionRuleType.AllowedPath).ToArray();
        if (repositoryAllowlist.Length > 0)
        {
            CheckAllowlist("policy:scope", repositoryAllowlist.Select(rule => rule.Spec.Path!),
                repositoryAllowlist.Max(rule => rule.Spec.Severity), distinctPaths, findings);
        }

        foreach (var rule in EffectiveRules(inputs))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (rule.Spec.Type == ProtectionRuleType.ProtectedPath)
            {
                var glob = IntentValidation.Glob(rule.Spec.Path);
                foreach (var (path, file) in distinctPaths.Where(item => glob.IsMatch(item.Path)))
                {
                    findings.Add(Confirmed(rule.Id, rule.Spec.Severity, path, AddedLine(file, path),
                        "The pull request touches a protected path.", $"GitHub change type: {file.Status}.",
                        "Restore the protected path or request a reviewed, head-specific exception."));
                }
            }
            else if (rule.Spec.Test is { } selector &&
                (rule.Spec.Type == ProtectionRuleType.RequiredRegressionTest || rule.Spec.Assertion == "test"))
            {
                var finding = EvaluateTest(rule, evaluation.Tests.GetValueOrDefault(selector));
                if (finding is not null)
                {
                    findings.Add(finding);
                }
            }
            else if (rule.Spec.Type != ProtectionRuleType.AllowedPath)
            {
                var finding = ArtifactChecks.Evaluate(rule, evaluation.Artifacts.GetValueOrDefault(rule.Spec.Path!),
                    cancellationToken);
                if (finding is not null)
                {
                    findings.Add(finding);
                }
            }
        }

        return findings.Select(finding =>
        {
            var exception = inputs.Overrides.FirstOrDefault(item => item.RuleId == finding.RuleId &&
                (item.Path is null || item.Path == finding.Path));
            return exception is not null && finding.Category != FindingCategory.IncompleteVerification
                ? finding with { OverrideId = exception.Id } : finding;
        }).ToArray();
    }

    public static IEnumerable<PolicyRule> EffectiveRules(IntentInputs inputs)
    {
        if (inputs.Intent is { } intent)
        {
            var severity = intent.Severity ?? new IntentSeverity();
            var paths = (intent.ProtectedPaths ?? []).Select((path, index) => new PolicyRule($"intent:path:{index + 1}",
                new IntentRuleSpec(ProtectionRuleType.ProtectedPath, Path: path, Severity: severity.ScopeViolation)));
            var contracts = (intent.ProtectedContracts ?? []).Select((rule, index) =>
                new PolicyRule($"intent:contract:{index + 1}", rule with { Severity = severity.ContractViolation }));
            var tests = (intent.RequiredTests ?? []).Select((test, index) => new PolicyRule($"intent:test:{index + 1}",
                new IntentRuleSpec(ProtectionRuleType.RequiredRegressionTest, Test: test, Severity: severity.RegressionFailure)));
            var assertions = (intent.BehaviourAssertions ?? []).Select((rule, index) =>
                new PolicyRule($"intent:assertion:{index + 1}", rule));
            foreach (var rule in paths.Concat(contracts).Concat(tests).Concat(assertions))
            {
                yield return rule;
            }
        }

        foreach (var rule in inputs.Rules)
        {
            yield return rule;
        }
    }

    private static void CheckAllowlist(string id, IEnumerable<string> paths, FindingSeverity severity,
        IEnumerable<(string Path, ChangedPath File)> files, List<IntentFinding> findings)
    {
        var patterns = paths.Select(IntentValidation.Glob).ToArray();
        foreach (var (path, file) in files)
        {
            if (!patterns.Any(pattern => pattern.IsMatch(path)))
            {
                findings.Add(Confirmed(id, severity, path, AddedLine(file, path), "The changed path is outside approved scope.",
                    $"GitHub change type: {file.Status}. No allowlist pattern matched this path.",
                    "Restore the file or request approval of a revision that includes the change."));
            }
        }
    }

    private static IntentFinding? EvaluateTest(PolicyRule rule, TestProof? proof)
    {
        var spec = rule.Spec;
        var evidence = proof is null ? "No verified result for the required workflow and job." :
            $"{proof.Reason} Run: {proof.RunId}; attempt: {proof.Attempt}; job: {proof.JobId}.";
        return proof?.Status switch
        {
            "pass" => null,
            "fail" => Confirmed(rule.Id, spec.Severity, spec.Test!.WorkflowPath, null,
                spec.Type == ProtectionRuleType.BehaviourAssertion ?
                    "The configured behaviour test failed." : "The required regression test failed.",
                evidence, "Resolve the failing test and re-run the trusted workflow for this exact head."),
            _ => Unknown(rule.Id, spec.Severity, spec.Test!.WorkflowPath,
                "The required test result could not be verified.", evidence,
                "Run the approved workflow and required job against this exact head.")
        };
    }

    private static int? AddedLine(ChangedPath file, string path)
    {
        if (file.Status == "removed" || file.PreviousPath == path || file.Patch is null)
        {
            return null;
        }

        int? lineNumber = null;
        foreach (var line in file.Patch.Split('\n'))
        {
            if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                var plus = line.IndexOf(" +", StringComparison.Ordinal);
                if (plus < 0)
                {
                    continue;
                }

                var start = plus + 2;
                var end = start;
                while (end < line.Length && char.IsAsciiDigit(line[end]))
                {
                    end++;
                }

                lineNumber = int.TryParse(line.AsSpan(start, end - start), out var parsed) ? parsed : null;
            }
            else if (line.StartsWith('+') && lineNumber is > 0)
            {
                return lineNumber;
            }
            else if (!line.StartsWith('-') && lineNumber is not null)
            {
                lineNumber++;
            }
        }

        return null;
    }

    internal static IntentFinding Confirmed(string id, FindingSeverity severity, string? path, int? line,
        string explanation, string evidence, string remediation) =>
        new(id, FindingCategory.ConfirmedViolation, severity, path, line, explanation, evidence, remediation);

    internal static IntentFinding Unknown(string id, FindingSeverity severity, string? path,
        string explanation, string evidence, string remediation) =>
        new(id, FindingCategory.IncompleteVerification, severity, path, null, explanation, evidence, remediation);
}
