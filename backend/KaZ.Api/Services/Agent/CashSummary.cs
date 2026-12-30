using KaZ.Api.Contracts;

namespace KaZ.Api.Services.Agent;

public static class CashSummary
{
    public static CashSummaryResponse Of(CashProjection projection, bool isInfeasible = false)
    {
        var target = projection.AtTarget.Date;
        var lowestAfter = projection.Days.Where(d => d.Date > target).MinBy(d => d.Cash)!;
        // Titik terendah setelah target punya kolom sendiri, jadi peringatan yang sama tidak ditulis dua kali.
        var warnings = projection.Warnings
            .Where(w => w != CashWarning.LowestBelowMinimum || projection.Lowest.Date < target)
            .Select(w => PlanExplanation.Warning(w, projection)).OfType<string>();

        return new CashSummaryResponse(
            projection.AtTarget.Cash, PlanExplanation.StatusOf(projection),
            isInfeasible ? PlanExplanation.InfeasibleText(projection) : PlanExplanation.StatusText(projection),
            lowestAfter.Cash, lowestAfter.Date, lowestAfter.Cash < projection.MinimumCash, [.. warnings]);
    }
}
