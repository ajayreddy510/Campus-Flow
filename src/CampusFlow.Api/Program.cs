using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Repositories;
using CampusFlow.Api.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var services = builder.Services;

// Render tells the container which port to listen on.
if (config["PORT"] is { Length: > 0 } port) builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

services.AddDatabase(config);
services.AddSingleton<AppOptions>();
services.AddSingleton<SigningKeyService>();
services.AddSingleton<PushService>();
services.AddSingleton<EmailSender>();
services.AddSingleton<OutboxSignal>();
services.AddSingleton<SiteUse>();
services.AddHttpClient("email", c => c.Timeout = TimeSpan.FromSeconds(20));

services.AddScoped<UserRepository>();
services.AddScoped<DriveRepository>();
services.AddScoped<DriveRegistrationRepository>();
services.AddScoped<AssessmentRepository>();
services.AddScoped<AnalyticsRepository>();
services.AddScoped<TrainingRepository>();
services.AddScoped<InterviewSlotRepository>();
services.AddScoped<OfferRepository>();
services.AddScoped<ReportRepository>();

services.AddScoped<NotificationService>();
services.AddScoped<TwoStepService>();
services.AddScoped<AuthService>();
services.AddScoped<MarksService>();
services.AddScoped<SkillService>();
services.AddScoped<SetupService>();
services.AddScoped<PlacementDriveService>();
services.AddScoped<StageImportService>();
services.AddScoped<SchedulingService>();
services.AddScoped<ResumeService>();
services.AddScoped<OfferService>();
services.AddScoped<ReportService>();
services.AddScoped<AssessmentService>();
services.AddScoped<InterviewService>();
services.AddScoped<TrainingService>();
services.AddScoped<AdminService>();
services.AddScoped<BroadcastService>();
services.AddScoped<DashboardService>();
if (!config.GetValue<bool>("DISABLE_WORKERS"))
{
    services.AddHostedService<DeliveryWorker>();
    services.AddHostedService<HousekeepingWorker>();
}

services.AddTokenAuthentication();
services.AddExceptionHandler<ApiExceptionHandler>();
services.AddProblemDetails();
services.AddOpenApi();
services.AddHealthChecks();
services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = ctx =>
    {
        // The UI shows one line, so put the actual messages in the title.
        var messages = ctx.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Where(m => m.Length > 0).Distinct().Take(3);
        return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = string.Join(" ", messages.Select(m => m.TrimEnd('.') + ".")) });
    });
services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(new AppOptions(config).AllowedOrigins).AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("Content-Disposition").SetPreflightMaxAge(TimeSpan.FromHours(1))));
services.Configure<ForwardedHeadersOptions>(o =>
{
    // The platform's proxy is the only route in, and its address is not fixed.
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});
services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.OnRejected = async (ctx, ct) => await ctx.HttpContext.Response.WriteAsJsonAsync(new ProblemDetails { Status = 429, Title = "Too many requests. Wait a minute and try again." }, ct);
    // Render sits behind Cloudflare, which reports the real client here.
    static string Client(HttpContext http) => http.Request.Headers["CF-Connecting-IP"].FirstOrDefault() ?? http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    FixedWindowRateLimiterOptions PerMinute(int permits) => new() { PermitLimit = permits, Window = TimeSpan.FromMinutes(1) };
    // A whole campus can share one address, so this is generous. Accounts also lock on their own after repeated failures.
    var limit = config.GetValue("AUTH_RATE_LIMIT", 600);
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(Client(http), _ => PerMinute(limit)));
    o.AddPolicy("reset-link", http => RateLimitPartition.GetFixedWindowLimiter(Client(http), _ => PerMinute(Math.Min(limit, 60))));
    o.AddPolicy("unlimited", _ => RateLimitPartition.GetNoLimiter(""));

    // In a rush, requests wait their turn instead of running the database out of connections (20, see DatabaseSetup).
    // Checking passwords is slow by design, so sign-ins have their own line and do not hold up everyone else.
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        http.Request.Path.StartsWithSegments("/health") ? RateLimitPartition.GetNoLimiter("health")
        : http.Request.Path.StartsWithSegments("/api/v1/auth") && !http.Request.Path.StartsWithSegments("/api/v1/auth/refresh") ? Queue("auth", 4)
        : Queue("rest", 12));
    static RateLimitPartition<string> Queue(string name, int atOnce) =>
        RateLimitPartition.GetConcurrencyLimiter(name, _ => new ConcurrencyLimiterOptions { PermitLimit = atOnce, QueueLimit = 1000, QueueProcessingOrder = QueueProcessingOrder.OldestFirst });
});

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DatabaseSetup.PrepareAsync(db);
    await DatabaseMove.RunAsync(db, config, app.Logger);
    await app.Services.GetRequiredService<SigningKeyService>().LoadAsync(db);
    await app.Services.GetRequiredService<PushService>().LoadAsync(db);
    await Seeder.RunAsync(db, config, app.Environment.IsDevelopment(), app.Logger);
}

var use = app.Services.GetRequiredService<SiteUse>();
app.Use((http, next) => { if (http.Request.Path.StartsWithSegments("/api")) use.Seen(); return next(http); });
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "CampusFlow API"));
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
app.MapHealthChecks("/health");
app.MapControllers();
app.Run();

public partial class Program;
