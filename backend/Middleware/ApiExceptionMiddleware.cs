using EstudaConcursos.Application;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Npgsql;
namespace EstudaConcursos.Middleware;

public sealed class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception exception) when (!context.Response.HasStarted)
        {
            var status = exception switch
            {
                AppException error => error.Status,
                AntiforgeryValidationException => StatusCodes.Status400BadRequest,
                BadHttpRequestException error => error.StatusCode,
                DbUpdateConcurrencyException => StatusCodes.Status409Conflict,
                DbUpdateException { InnerException: PostgresException { SqlState: "23505" } } => StatusCodes.Status409Conflict,
                NpgsqlException => StatusCodes.Status503ServiceUnavailable,
                _ => StatusCodes.Status500InternalServerError
            };
            var detail = exception switch
            {
                AppException error => error.Message,
                AntiforgeryValidationException => "A sessão de segurança expirou. Atualize a página e tente novamente.",
                BadHttpRequestException => "A solicitação é inválida ou excede o tamanho permitido.",
                DbUpdateConcurrencyException => "O processamento foi atualizado por outra execução. Atualize a lista antes de tentar novamente.",
                DbUpdateException { InnerException: PostgresException { SqlState: "23505" } } =>
                    "O registro já existe. Atualize a lista antes de tentar novamente.",
                NpgsqlException => "Banco de dados indisponível. Verifique o PostgreSQL local e as migrations.",
                _ => "Ocorreu um erro inesperado. Tente novamente."
            };
            if (status == StatusCodes.Status500InternalServerError)
                logger.LogError("Erro {TraceId}: {ErrorType}", context.TraceIdentifier, exception.GetType().Name);
            var extensions = new Dictionary<string, object?> { ["traceId"] = context.TraceIdentifier };
            if (exception is AppException { ProviderError: not null } failure)
                extensions["providerError"] = failure.ProviderError;
            await Results.Problem(statusCode: status, title: detail, extensions: extensions).ExecuteAsync(context);
        }
    }
}
