using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace EstudaConcursos.Application;

public static class AiPayload
{
    // Preserves accents in model input without changing property names or allowing HTML-sensitive characters.
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };
    public static string Serialize(object data) => JsonSerializer.Serialize(data, Options);
}
