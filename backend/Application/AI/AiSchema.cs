namespace EstudaConcursos.Application;

public static class AiSchema
{
    public static object Text => new { type = "string" };
    public static object BoundedText(int maximumLength) => new { type = "string", pattern = @"^[\s\S]{0," + maximumLength + "}$" };
    public static object Integer => new { type = "integer" };
    public static object Boolean => new { type = "boolean" };
    public static object Array(object items) => new { type = "array", items };
    public static object Object(params (string Name, object Schema)[] fields) => new
    {
        type = "object",
        properties = fields.ToDictionary(x => x.Name, x => x.Schema),
        required = fields.Select(x => x.Name).ToArray(),
        additionalProperties = false
    };
}
