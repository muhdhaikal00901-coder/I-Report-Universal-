using Microsoft.EntityFrameworkCore;
using MIS.KPI.Data;
using MIS.KPI.Models.KPI;

namespace MIS.KPI.Services.Kpi;

/// <summary>
/// Validates and saves KPI score updates.
/// </summary>
public sealed class WeightedKpiService
{
    private readonly AppDbContext _db;

    public WeightedKpiService(AppDbContext db)
    {
        _db = db;
    }

    public async Task SaveScoreAsync(MisKpiWeightEntity row, ScoringService scoring)
    {
        if (row.Score is null)
            row.Score = scoring.Score(
                row.RawResult ?? 0,
                1,
                row.HasMajorIncident,
                row.RecoveredLate);

        scoring.ValidateEvidence(row.Score.Value, row.Evidence);

        if (row.Weight <= 0)
            throw new InvalidOperationException("Weight must be greater than zero.");

        var otherWeights = await _db.MisKpiWeights
            .Where(x => x.FY == row.FY && x.Month == row.Month && x.Id != row.Id)
            .SumAsync(x => (double?)x.Weight) ?? 0;

        if (otherWeights + row.Weight > 1.00001)
            throw new InvalidOperationException("KPI weights cannot exceed 100%.");

        _db.Update(row);
        await _db.SaveChangesAsync();
    }
}
