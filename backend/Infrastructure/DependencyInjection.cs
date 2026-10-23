using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
namespace EstudaConcursos.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddDbContext<StudyDbContext>(options =>
        {
            var connectionString = configuration.GetConnectionString("DefaultConnection") ??
                throw new InvalidOperationException("Configure ConnectionStrings:DefaultConnection no appsettings local.");
            if (configuration["Database:Host"] is { Length: > 0 } databaseHost)
                connectionString = new NpgsqlConnectionStringBuilder(connectionString) { Host = databaseHost }.ConnectionString;
            options.UseNpgsql(connectionString);
        });
        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<StudyDbContext>());
        services.AddScoped<ITopicRepository, TopicRepository>();
        services.AddScoped<IQuestionRepository, QuestionRepository>();
        services.AddScoped<IStudyRepository, StudyRepository>();
        services.AddScoped<IReportingQueries, ReportingQueries>();
        services.AddScoped<IJobRepository, JobRepository>();
        services.AddScoped<INoticeRepository, NoticeRepository>();
        services.AddScoped<INoticeFileStorage, LocalNoticeFileStorage>();
        services.AddScoped<IPdfTextExtractor, PdfPigTextExtractor>();
        services.AddScoped<IPublicExamSourceReader, PublicExamSourceReader>();
        services.AddScoped<IExamSourceRepository, ExamSourceRepository>();
        services.AddHttpClient("ExamSources", client => client.Timeout = TimeSpan.FromSeconds(20))
            .ConfigurePrimaryHttpMessageHandler(PublicExamSourceReader.Handler);
        services.AddScoped<IDatabaseHealth, DatabaseHealth>();
        services.AddScoped<IUserAccounts, IdentityUserAccounts>();
        services.AddIdentity<User, IdentityRole>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 8;
            options.Password.RequireNonAlphanumeric = false;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
        }).AddEntityFrameworkStores<StudyDbContext>().AddDefaultTokenProviders();
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "EstudaConcursos.Auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;
            options.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = context => { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; },
                OnRedirectToAccessDenied = context => { context.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; }
            };
        });
        services.AddOptions<AiOptions>().Bind(configuration.GetSection("Ai"))
            .Validate(settings => settings.RequestTimeoutSeconds is >= 30 and <= 240,
                "Ai:RequestTimeoutSeconds deve estar entre 30 e 240 segundos.").ValidateOnStart();
        services.Configure<ChatGptOptions>(configuration.GetSection("ChatGpt"));
        services.AddOptions<JobWorkerOptions>().Bind(configuration.GetSection("Jobs"))
            .Validate(settings => settings.Concurrency is >= 1 and <= 4, "Jobs:Concurrency deve ser de 1 a 4.").ValidateOnStart();
        services.AddDataProtection();
        services.AddHttpContextAccessor();
        services.AddSingleton<ChatGptStore>();
        services.AddSingleton<IChatGptIdentityValidator, ChatGptIdentityValidator>();
        services.AddSingleton<ChatGptConnection>();
        services.AddSingleton<IChatGptConnection>(provider => provider.GetRequiredService<ChatGptConnection>());
        services.AddScoped<AiUserContext>();
        services.AddScoped<AiRequestAccess>();
        services.AddHttpClient("ChatGptAuth", client => client.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        // O token vinculado do adaptador controla o prazo e o cancelamento da sessão/solicitação.
        services.AddHttpClient<IAiClient, OpenAiClient>(options => options.Timeout = Timeout.InfiniteTimeSpan);
        if (!environment.IsEnvironment("Testing"))
            services.AddHostedService<JobWorker>();
        return services;
    }
}
