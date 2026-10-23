using EstudaConcursos.Application.Abstractions;

namespace EstudaConcursos.Application;

public sealed class ChatGptService(IChatGptConnection connection)
{
    public ChatGptStatus Status(string userId) => connection.Status(userId);
    public Task<ChatGptConnectResponse> Connect(string userId, ChatGptConnectInput input, CancellationToken ct) => connection.Connect(userId, input, ct);
    public Task<bool> Complete(ChatGptCallback input, CancellationToken ct) => connection.Complete(input, ct);
    public Task<ChatGptStatus> Preferences(string userId, ChatGptPreferenceInput input, CancellationToken ct) => connection.Preferences(userId, input, ct);
    public Task<ChatGptStatus> RefreshModels(string userId, ChatGptProfileInput input, CancellationToken ct) => connection.RefreshModels(userId, input, ct);
    public Task<ChatGptDisconnectResponse> Disconnect(string userId, ChatGptProfileInput input, CancellationToken ct) => connection.Disconnect(userId, input, ct);
}
