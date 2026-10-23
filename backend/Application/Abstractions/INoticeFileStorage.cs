namespace EstudaConcursos.Application.Abstractions;

public interface INoticeFileStorage
{
    Task SaveAsync(string storageName, ReadOnlyMemory<byte> contents, CancellationToken ct);
    Task<Stream> OpenReadAsync(string storageName, CancellationToken ct);
    Task DeleteAsync(string storageName, CancellationToken ct);
}
