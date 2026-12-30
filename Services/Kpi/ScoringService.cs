namespace MIS.KPI.Services.Kpi;

/// <summary>
/// Applies the standard 1-5 KPI scoring rules and governance overrides.
/// </summary>
public sealed class ScoringService
{
    public int Score(double rawResult, double target, bool hasMajorIncident, bool recoveredLate)
    {
        var baseScore = ComputeBaseScore(rawResult, target);

        if (hasMajorIncident)
            return Math.Min(baseScore, 2);

        if (recoveredLate)
            return Math.Min(baseScore, 3);

        return baseScore;
    }

    public int ComputeBaseScore(double rawResult, double target)
    {
        if (target == 0)
            return rawResult <= 0 ? 3 : 1;

        var ratio = rawResult / target;

        if (ratio >= 1.15)
            return 5;
        if (ratio > 1.0)
            return 4;
        if (ratio >= 0.95)
            return 3;
        if (ratio >= 0.75)
            return 2;

        return 1;
    }

    public void ValidateEvidence(int score, string evidence)
    {
        if (score >= 4 && string.IsNullOrWhiteSpace(evidence))
            throw new InvalidOperationException("Score 4 or 5 requires evidence.");
    }
}
