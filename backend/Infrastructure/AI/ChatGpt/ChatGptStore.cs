using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EstudaConcursos.Application;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace EstudaConcursos.Infrastructure;

public sealed class ChatGptProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ClientId { get; set; } = "";
    public string Subject { get; set; } = "";
    public string? Email { get; set; }
    public string AccessToken { get; set; } = "";
    public string? RefreshToken { get; set; }
    public string? IdToken { get; set; }
    public string[] Scopes { get; set; } = [];
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? EarliestRefreshAt { get; set; }
    public string? Model { get; set; }
    public List<ChatGptModel> Models { get; set; } = [];
    public bool PlanEnabled => Scopes.Contains("chatgpt.tokens.use.direct") && Scopes.Contains("resource.invoke");
    public bool Connected => AccessToken.Length > 0;
}

public sealed class ChatGptUserState
{
    public string? Source { get; set; }
    public string? ActiveProfileId { get; set; }
    public string? LastError { get; set; }
    public List<ChatGptProfile> Profiles { get; set; } = [];
}

public sealed class ChatGptStore(IHostEnvironment environment, IDataProtectionProvider protection, IOptions<AiOptions> options)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new();
    private readonly object hostGate = new();
    private string DirectoryPath => Path.Combine(environment.ContentRootPath, "private", "chatgpt");
    public SemaphoreSlim Gate(string userId) => gates.GetOrAdd(userId, _ => new(1, 1));
    private string PathFor(string userId) => Path.Combine(DirectoryPath,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId))) + ".protected");
    public string Source(ChatGptUserState state) => state.Source ?? options.Value.Provider;

    public ChatGptUserState Read(string userId)
    {
        var path = PathFor(userId);
        if (!File.Exists(path)) return new();
        try
        {
            return JsonSerializer.Deserialize<ChatGptUserState>(protection.CreateProtector("EstudaConcursos.ChatGpt.v1", userId)
                .Unprotect(File.ReadAllText(path))) ?? throw new JsonException();
        }
        catch (Exception error) when (error is CryptographicException or JsonException)
        {
            throw new AppException(409, "Não foi possível ler a conexão protegida do ChatGPT. Verifique as chaves persistentes da aplicação.");
        }
    }

    public void Save(string userId, ChatGptUserState state) => Write(PathFor(userId),
        protection.CreateProtector("EstudaConcursos.ChatGpt.v1", userId).Protect(JsonSerializer.Serialize(state)));

    public string HostId()
    {
        lock (hostGate)
        {
            var path = Path.Combine(DirectoryPath, "host-id");
            if (File.Exists(path)) return File.ReadAllText(path);
            var id = "urn:uuid:" + Guid.NewGuid();
            Write(path, id);
            return id;
        }
    }

    private void Write(string path, string content)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(DirectoryPath);
        else Directory.CreateDirectory(DirectoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, fileOptions))
            using (var writer = new StreamWriter(stream)) writer.Write(content);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
