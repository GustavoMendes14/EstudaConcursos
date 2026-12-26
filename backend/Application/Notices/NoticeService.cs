using System.Security.Cryptography;
using System.Text.Json;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Domain;
namespace EstudaConcursos.Application;

public sealed class NoticeService(INoticeRepository repository, IJobRepository jobs, JobService jobService,
    INoticeFileStorage storage, IUnitOfWork unitOfWork, IExamSourceRepository? sources = null)
{
    private const int MaximumBytes = 15 * 1024 * 1024;
    public Task<IReadOnlyList<NoticeResponse>> List(string userId, CancellationToken ct) => repository.ListAsync(userId, ct);
    public async Task<IReadOnlyList<ExamSourceResponse>> Sources(string userId, Guid id, CancellationToken ct)
    {
        _ = await repository.FindAsync(userId, id, ct) ?? throw new AppException(404, "Concurso não encontrado.");
        return sources is null ? [] : await sources.ListAsync(userId, id, ct);
    }
    public async Task Settings(string userId, Guid id, ContestSettingsInput input, CancellationToken ct)
    {
        var notice = await repository.FindAsync(userId, id, ct) ?? throw new AppException(404, "Concurso não encontrado.");
        var domains = SourceDomainRules.Parse(input.SourceDomains);
        notice.Board = Guard.Text(input.Board, "Banca", 150);
        notice.SourceDomains = string.Join(", ", domains);
        notice.ResearchAfterAnalysis = input.ResearchAfterAnalysis;
        await unitOfWork.SaveChangesAsync(ct);
    }
    public async Task<NoticeDownload> Download(string userId, Guid id, CancellationToken ct)
    {
        var notice = await repository.FindAsync(userId, id, ct) ?? throw new AppException(404, "Edital não encontrado.");
        return new(await storage.OpenReadAsync(notice.StorageName, ct), notice.FileName);
    }
    public async Task<JobResponse> Upload(string userId, string fileName, long length, Stream content, string role, CancellationToken ct,
        bool researchAfterAnalysis = true, string sourceDomains = "", string? title = null)
    {
        jobService.RequireConfigured();
        if (length is < 5 or > MaximumBytes || !Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            throw new AppException(400, "Envie um PDF de até 15 MB.");
        role = role.Trim();
        title = string.IsNullOrWhiteSpace(title) ? "" : Guard.Text(title, "Nome do concurso", 300);
        var domains = SourceDomainRules.Parse(sourceDomains);
        if (role.Length > 300)
            throw new AppException(400, "O cargo deve ter até 300 caracteres.");
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(buffer, ct)) != 0)
        {
            if (memory.Length + read > MaximumBytes)
                throw new AppException(400, "Envie um PDF de até 15 MB.");
            await memory.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        var bytes = memory.ToArray();
        if (bytes.Length < 5 || !bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
            throw new AppException(400, "O arquivo não possui uma assinatura PDF válida.");
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var notice = await repository.FindDuplicateAsync(userId, hash, role, ct);
        if (notice is null)
        {
            notice = new ExamNotice
            {
                UserId = userId,
                FileName = Guard.Text(Path.GetFileName(fileName), "Nome do arquivo", 250),
                StorageName = Guid.NewGuid().ToString("N") + ".pdf",
                Sha256 = hash,
                Role = role,
                Title = title
            };
            await storage.SaveAsync(notice.StorageName, bytes, ct);
            repository.Add(notice);
            try
            {
                await unitOfWork.SaveChangesAsync(ct);
            }
            catch { await storage.DeleteAsync(notice.StorageName, CancellationToken.None); throw; }
        }
        if (title.Length > 0) notice.Title = title;
        notice.ResearchAfterAnalysis = researchAfterAnalysis;
        if (domains.Length > 0) notice.SourceDomains = string.Join(", ", domains);
        await unitOfWork.SaveChangesAsync(ct);
        var existing = await jobs.FindNoticeAnalysisAsync(userId, JsonSerializer.Serialize(notice.Id), ct);
        return JobResponse.From(existing ?? await jobService.Enqueue(userId, JobKind.AnalyzeNotice, notice.Id, ct, notice.Id));
    }
}
