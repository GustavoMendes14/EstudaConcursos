using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EstudaConcursos.Infrastructure;

internal static class ResponsesStream
{
    public static async Task<JsonDocument> Read(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream);
        var data = new StringBuilder();
        var total = 0;
        var output = new StreamOutput();
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            total += line.Length;
            if (total > 16 * 1024 * 1024) throw new InvalidDataException("response_too_large");
            if (line.Length == 0)
            {
                if (data.Length == 0) continue;
                var result = Process(data.ToString(), output);
                data.Clear();
                if (result is not null) return result;
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (data.Length > 0) data.Append('\n');
                data.Append(line.AsSpan(5).TrimStart());
            }
        }
        if (data.Length > 0 && Process(data.ToString(), output) is { } final) return final;
        throw new InvalidDataException("stream_interrupted");
    }

    private static JsonDocument? Process(string data, StreamOutput output)
    {
        if (data == "[DONE]") return null; // O marcador sozinho não confirma conclusão.
        using var json = JsonDocument.Parse(data);
        var root = json.RootElement;
        if (!root.TryGetProperty("type", out var type)) return null;
        if (type.GetString() is "response.completed" or "response.failed" or "response.incomplete")
        {
            var response = root.GetProperty("response");
            return type.GetString() == "response.completed" && response.GetProperty("status").GetString() == "completed"
                ? output.Complete(response) : JsonDocument.Parse(response.GetRawText());
        }
        if (type.GetString() == "error")
        {
            var error = root.TryGetProperty("error", out var nested) ? nested : root;
            return JsonDocument.Parse(JsonSerializer.Serialize(new { status = "failed", error }));
        }
        output.Add(root, type.GetString());
        return null;
    }

    // Alguns streams entregam o conteúdo nos eventos incrementais e um snapshot final sem output.
    // Os índices mantêm mensagens/partes separadas; snapshots completos têm precedência sobre deltas.
    private sealed class StreamOutput
    {
        private readonly SortedDictionary<int, JsonObject> items = [];
        private readonly SortedDictionary<(int Output, int Content), Part> parts = [];

        public void Add(JsonElement root, string? type)
        {
            if (!root.TryGetProperty("output_index", out var index) || !index.TryGetInt32(out var outputIndex) || outputIndex < 0) return;
            if (type is "response.output_item.added" or "response.output_item.done")
            {
                var item = root.GetProperty("item");
                items[outputIndex] = JsonNode.Parse(item.GetRawText())!.AsObject();
                if (item.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                {
                    var i = 0;
                    foreach (var part in content.EnumerateArray()) Snapshot(outputIndex, i++, part);
                }
                return;
            }
            if (!root.TryGetProperty("content_index", out var contentIndexElement) ||
                !contentIndexElement.TryGetInt32(out var contentIndex) || contentIndex < 0) return;
            if (type is "response.content_part.added" or "response.content_part.done")
                Snapshot(outputIndex, contentIndex, root.GetProperty("part"));
            else if (type is "response.output_text.delta" or "response.output_text.done" or "response.refusal.delta" or "response.refusal.done")
            {
                var refusal = type.StartsWith("response.refusal", StringComparison.Ordinal);
                var key = refusal ? "refusal" : "text";
                var part = Get(outputIndex, contentIndex, refusal ? "refusal" : "output_text");
                if (type.EndsWith(".delta", StringComparison.Ordinal)) part.Text.Append(root.GetProperty("delta").GetString());
                else part.Replace(root.GetProperty(key).GetString());
            }
        }

        private void Snapshot(int outputIndex, int contentIndex, JsonElement snapshot)
        {
            var type = snapshot.GetProperty("type").GetString();
            if (type is not ("output_text" or "refusal")) return;
            var key = type == "refusal" ? "refusal" : "text";
            if (snapshot.TryGetProperty(key, out var text)) Get(outputIndex, contentIndex, type).Replace(text.GetString());
        }

        private Part Get(int outputIndex, int contentIndex, string type)
        {
            var key = (outputIndex, contentIndex);
            if (!parts.TryGetValue(key, out var part)) parts[key] = part = new Part(type);
            return part;
        }

        public JsonDocument Complete(JsonElement response)
        {
            var completed = JsonNode.Parse(response.GetRawText())!.AsObject();
            var finalItems = new SortedDictionary<int, JsonNode?>();
            if (completed["output"] is JsonArray finalOutput)
                for (var i = 0; i < finalOutput.Count; i++) finalItems[i] = finalOutput[i]?.DeepClone();
            foreach (var index in items.Keys.Concat(parts.Keys.Select(x => x.Output)).Distinct().Order())
            {
                if (!finalItems.TryGetValue(index, out var node) || node is null)
                    finalItems[index] = node = items.TryGetValue(index, out var item) ? item.DeepClone()
                        : new JsonObject { ["type"] = "message", ["role"] = "assistant" };
                if (node is not JsonObject message || message["type"]?.GetValue<string>() != "message") continue;
                var content = new SortedDictionary<int, JsonNode?>();
                if (message["content"] is JsonArray finalContent)
                    for (var i = 0; i < finalContent.Count; i++) content[i] = finalContent[i]?.DeepClone();
                foreach (var (key, part) in parts.Where(x => x.Key.Output == index))
                {
                    var field = part.Type == "refusal" ? "refusal" : "text";
                    if (!content.TryGetValue(key.Content, out var finalPart) || finalPart is null ||
                        string.IsNullOrEmpty(finalPart[field]?.GetValue<string>()))
                        content[key.Content] = new JsonObject { ["type"] = part.Type, [field] = part.Text.ToString() };
                }
                message["content"] = new JsonArray(content.Values.ToArray());
            }
            completed["output"] = new JsonArray(finalItems.Values.ToArray());
            return JsonDocument.Parse(completed.ToJsonString());
        }

        private sealed class Part(string type)
        {
            public string Type { get; } = type;
            public StringBuilder Text { get; } = new();
            public void Replace(string? text)
            {
                if (string.IsNullOrEmpty(text)) return;
                Text.Clear(); Text.Append(text);
            }
        }
    }
}
