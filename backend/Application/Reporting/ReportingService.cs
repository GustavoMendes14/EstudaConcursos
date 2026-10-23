using EstudaConcursos.Application.Abstractions;
namespace EstudaConcursos.Application;

public sealed class ReportingService(IReportingQueries queries)
{
    public async Task<DashboardResponse> Dashboard(string userId, CancellationToken ct, Guid? contestId = null)
    {
        var totals = await queries.GetTotalsAsync(userId, ct, contestId);
        return new(totals.Topics, totals.Questions, totals.Answered, totals.Correct,
            totals.Answered == 0 ? 0 : Math.Round(100.0 * totals.Correct / totals.Answered, 1), totals.RecentSessions);
    }
    public Task<PageResponse<SessionSummary>> History(string userId, int? page, CancellationToken ct, Guid? contestId = null) =>
        queries.GetHistoryAsync(userId, Math.Clamp(page ?? 1, 1, 100000), ct, contestId);
}
