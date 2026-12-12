using WardMate.RuntimeSettings;
using WardMate.Auditing;
using WardMate.SharedKernel.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Infrastructure;
using WardMate.Services.ApplicationWorkflow.API;

var builder = WebApplication.CreateBuilder(args);
// Short-lived cache of IAM access-context answers shared by every IAM HttpClient in this service.
builder.Services.AddAccessContextCache();

builder.Services.AddControllers().ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = context =>
    new BadRequestObjectResult(new ValidationProblemDetails(context.ModelState.Where(x => x.Value?.Errors.Count > 0)
        .ToDictionary(x => x.Key, _ => new[] { "Trường dữ liệu bị thiếu hoặc không đúng định dạng." }))
    { Status = 400, Title = "Dữ liệu không hợp lệ.", Extensions = { ["code"] = "validation.failed" } }));
var deadlinePolicy = builder.Configuration.GetSection("ReviewDeadline").Get<WardMate.Services.ApplicationWorkflow.Domain.ReviewDeadlinePolicy>() ?? new();
if (deadlinePolicy.Enabled) deadlinePolicy.Validate();
// SYS-SETTINGS-01: mỗi lần dựng handler đọc giá trị IT_ADMIN hiện hành; khóa cấu hình ReviewDeadline:* là giá trị dự phòng.
builder.Services.AddRuntimeSettings(builder.Configuration);
builder.Services.AddTransient(sp => WardMate.Services.ApplicationWorkflow.Application.ReviewDeadlineSettings.Effective(deadlinePolicy, sp.GetRequiredService<IRuntimeSettings>()));
builder.Services.AddWorkflowApplication();
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient<IDocumentContentsClient, DocumentContentsClient>(client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddWorkflowInfrastructure(builder.Configuration);
builder.Services.AddWorkflowSecurity(builder.Configuration);
builder.Services.AddWardMateBrowserCors(builder.Configuration, builder.Environment);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddHealthChecks().AddReadyProbe<WorkflowDbContext>("database", (db, ct) => db.Database.CanConnectAsync(ct))
    .AddCheck<WardMate.EventBus.RabbitHealthCheck>("rabbitmq", tags: [DependencyHealth.ReadyTag]);
builder.Services.AddExceptionHandler<WorkflowValidationExceptionHandler>();
builder.Services.AddGlobalExceptionHandling();

var app = builder.Build();

var staffingOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<StaffingOptions>>().Value;
if (staffingOptions.SkipShiftCheck)
{
    app.Logger.LogWarning("Staffing shift check is DISABLED (test mode). Do not use in production.");
}

if (builder.Configuration.GetValue("Database:AutoMigrate", false))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<WorkflowDbContext>().Database.MigrateAsync();
}

app.UseGlobalExceptionHandling();
if (app.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("Swagger:Enabled")) { app.UseSwagger(); app.UseSwaggerUI(); }
app.UseCors(BrowserCorsExtensions.PolicyName);
app.UseAuditTrustedProxy(builder.Configuration);
    app.UseAuthentication();
    app.UseMiddleware<WardMate.SharedKernel.Web.AccountSessionMiddleware>();
app.UseMiddleware<WorkflowAccessMiddleware>();
app.UseAuthorization();
app.MapControllers();
app.MapWardMateHealth();
app.MapGet("/", () => Results.Ok(new { service = "WardMate.Services.ApplicationWorkflow" }));

app.Run();

public partial class Program;


