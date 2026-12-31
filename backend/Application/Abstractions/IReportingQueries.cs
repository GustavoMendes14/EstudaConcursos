namespace EstudaConcursos.Application.Abstractions;

public interface IReportingQueries
{
    Task<StudyTotals> GetTotalsAsync(string userId, CancellationToken ct, Guid? contestId = null);
    Task<PageResponse<SessionSummary>> GetHistoryAsync(string userId, int page, CancellationToken ct, Guid? contestId = null);
    Task<ReportingDataset> GetReportingDatasetAsync(string userId, CancellationToken ct, Guid? contestId = null);
}
