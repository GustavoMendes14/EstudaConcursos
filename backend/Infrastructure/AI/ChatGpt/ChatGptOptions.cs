namespace EstudaConcursos.Infrastructure;

public sealed class ChatGptOptions
{
    public string RedirectUri { get; set; } = "http://127.0.0.1:5150/api/chatgpt/callback";
}
