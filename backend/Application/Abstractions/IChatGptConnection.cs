namespace EstudaConcursos.Application.Abstractions;

public interface IChatGptConnection
{
    ChatGptStatus Status(string userId);
    Task<ChatGptConnectResponse> Connect(string userId, ChatGptConnectInput input, CancellationToken ct);
    Task<bool> Complete(ChatGptCallback input, CancellationToken ct);
    Task<ChatGptStatus> Preferences(string userId, ChatGptPreferenceInput input, CancellationToken ct);
    Task<ChatGptStatus> RefreshModels(string userId, ChatGptProfileInput input, CancellationToken ct);
    Task<ChatGptDisconnectResponse> Disconnect(string userId, ChatGptProfileInput input, CancellationToken ct);
}
