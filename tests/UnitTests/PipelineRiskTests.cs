using DevShield.Application.Pipeline;
using DevShield.Domain;

namespace DevShield.UnitTests;

public sealed class PipelineRiskTests
{
    [Theory]
    [InlineData(false, true, AnalysisStatus.Completed, "Passed")]
    [InlineData(false, false, AnalysisStatus.Partial, "Incomplete")]
    [InlineData(true, true, AnalysisStatus.Completed, "Blocked")]
    [InlineData(true, false, AnalysisStatus.Partial, "Blocked")]
    [InlineData(true, false, AnalysisStatus.Cancelled, "Cancelled")]
    public void RequiredVerdict(bool violation, bool complete, AnalysisStatus status, string expected)
    {
        RiskEvidence[] evidence = violation ? [new("IntentLock", FindingCategory.ConfirmedViolation, FindingSeverity.High, false)] : [];
        Assert.Equal(expected, PipelineRiskCalculator.Calculate(evidence, new RiskPolicy(), complete).Verdict(status));
    }

    [Fact]
    public void SeparatesConfirmedAdvisoryOverriddenAndIncompleteEvidence()
    {
        var risk = PipelineRiskCalculator.Calculate([
            new("IntentLock", FindingCategory.ConfirmedViolation, FindingSeverity.Info, false),
            new("CodeRipple", FindingCategory.PotentialImpact, FindingSeverity.Critical, false),
            new("IntentLock", FindingCategory.ConfirmedViolation, FindingSeverity.Critical, true),
            new("CodeRipple", FindingCategory.IncompleteVerification, FindingSeverity.High, false)
        ], new RiskPolicy { PotentialCeiling = RiskLevel.Medium }, requiredEngineFinished: true);

        Assert.Equal(RiskLevel.Medium, risk.Level);
        Assert.Equal(1, risk.Confirmed);
        Assert.Equal(1, risk.Potential);
        Assert.Equal(1, risk.Informational);
        Assert.Equal(1, risk.Incomplete);
        Assert.True(risk.RequiredVerificationComplete);
        Assert.False(risk.RequiredVerificationPassed);
        Assert.Equal(4, risk.Reasons.Count);
    }

    [Fact]
    public void RequiredGapsNeverPassAndAdvisoryBreakageCanStillRequireReview()
    {
        var policy = new RiskPolicy();
        var advisory = new RiskEvidence("CodeRipple", FindingCategory.ConfirmedViolation, FindingSeverity.High, false);
        var gap = new RiskEvidence("IntentLock", FindingCategory.IncompleteVerification, FindingSeverity.Critical, false);
        Assert.True(PipelineRiskCalculator.Calculate([advisory], policy, true).RequiredVerificationPassed);
        Assert.False(PipelineRiskCalculator.Calculate([advisory, gap], policy, true).RequiredVerificationComplete);
        Assert.False(PipelineRiskCalculator.Calculate([], policy, false).RequiredVerificationPassed);
        Assert.Equal(RiskLevel.Low, PipelineRiskCalculator.Calculate([], policy, true).Level);
    }
}
