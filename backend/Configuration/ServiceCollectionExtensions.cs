using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using EstudaConcursos.Application;
namespace EstudaConcursos.Configuration;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<AccountService>();
        services.AddScoped<TopicService>();
        services.AddScoped<TopicGuideService>();
        services.AddScoped<QuestionService>();
        services.AddScoped<StudyService>();
        services.AddScoped<SimulationService>();
        services.AddScoped<ReportingService>();
        services.AddScoped<NoticeService>();
        services.AddScoped<CalendarService>();
        services.AddScoped<JobService>();
        services.AddScoped<AiWorkflows>();
        services.AddScoped<PreviousExamSearch>();
        services.AddScoped<ExamPdfImportService>();
        services.AddScoped<ChatGptService>();
        return services;
    }
    public static IServiceCollection AddApiServices(this IServiceCollection services)
    {
        services.AddControllers().AddJsonOptions(options =>
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddProblemDetails();
        services.AddOpenApi();
        services.AddAuthorization();
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-XSRF-TOKEN";
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "local",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(5), QueueLimit = 0 }));
            options.AddPolicy("ai", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
        return services;
    }
}
