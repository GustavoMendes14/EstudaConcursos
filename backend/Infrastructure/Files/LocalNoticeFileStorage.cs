using EstudaConcursos.Application.Abstractions;
namespace EstudaConcursos.Infrastructure;

public sealed class LocalNoticeFileStorage(IWebHostEnvironment environment) : INoticeFileStorage
{
    private string DirectoryPath => Path.Combine(environment.ContentRootPath, "uploads");
    private string Resolve(string storageName)
    {
        if (Path.GetFileName(storageName) != storageName ||
            !Guid.TryParseExact(Path.GetFileNameWithoutExtension(storageName), "N", out _) ||
            !Path.GetExtension(storageName).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Identificador de armazenamento inválido.");
        return Path.Combine(DirectoryPath, storageName);
    }
    public async Task SaveAsync(string storageName, ReadOnlyMemory<byte> contents, CancellationToken ct)
    {
        var target = Resolve(storageName);
        Directory.CreateDirectory(DirectoryPath);
        await using var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        await stream.WriteAsync(contents, ct);
    }
    public Task<Stream> OpenReadAsync(string storageName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<Stream>(new FileStream(Resolve(storageName), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true));
    }
    public Task DeleteAsync(string storageName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        File.Delete(Resolve(storageName));
        return Task.CompletedTask;
    }
}
