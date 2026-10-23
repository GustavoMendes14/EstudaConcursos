namespace EstudaConcursos.Application;

public sealed record ChatGptModel(string Id, string Name);
public sealed record ChatGptProfileResponse(string Id, string Label, string? Email, bool Connected,
    bool PlanEnabled, string? Model, IReadOnlyList<ChatGptModel> Models);
public sealed record ChatGptStatus(string Source, bool Ready, bool ApiKeyConfigured, string? ActiveProfileId,
    IReadOnlyList<ChatGptProfileResponse> Profiles, string? LastError);
public sealed record ChatGptConnectInput(string? ProfileId = null);
public sealed record ChatGptConnectResponse(string AuthorizationUrl);
public sealed record ChatGptCallback(string? State, string? Code, string? ClientId, string? Error);
public sealed record ChatGptPreferenceInput(string Source, string? ProfileId = null, string? Model = null);
public sealed record ChatGptProfileInput(string ProfileId);
public sealed record ChatGptDisconnectResponse(bool RemoteRevoked, string Message);
