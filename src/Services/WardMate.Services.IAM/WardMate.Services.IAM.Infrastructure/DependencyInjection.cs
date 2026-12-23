using WardMate.RuntimeSettings;
using WardMate.Auditing;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WardMate.Services.IAM.Application.Interfaces;
using WardMate.Services.IAM.Infrastructure.Persistence;
using WardMate.Services.IAM.Infrastructure.Security;

namespace WardMate.Services.IAM.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddIamInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddRuntimeSettings(config); // SYS-SETTINGS-01
        services.AddSourceAudit<IamDbContext>(config, "iam");
        services.AddDbContext<IamDbContext>((sp, options) => options.AddInterceptors(sp.GetRequiredService<AuditConnectionInterceptor>()).UseNpgsql(
            config.GetConnectionString("Database") ?? throw new InvalidOperationException("ConnectionStrings:Database is required."))
            .UseSnakeCaseNamingConvention());
        services.AddOptions<JwtOptions>().Bind(config.GetSection("Jwt"))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Key) && Encoding.UTF8.GetByteCount(o.Key) >= 32, "Jwt:Key must contain at least 32 UTF-8 bytes.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Issuer) && !string.IsNullOrWhiteSpace(o.Audience), "JWT issuer and audience are required.")
            .Validate(o => o.AccessTokenMinutes is >= 1 and <= 60 && o.RefreshTokenDays is >= 1 and <= 30, "Invalid token lifetime.")
            .ValidateOnStart();
        services.AddSingleton(TimeProvider.System);
        services.AddHttpClient<WardMate.Services.IAM.Application.Accounts.ICategoryDirectory, CategoryDirectory>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize = 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddHttpClient<WardMate.Services.IAM.Application.Accounts.IWardApplicationCounter, WardApplicationCounter>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize = 64 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<WardMate.Services.IAM.Application.Accounts.IWardAdministration, WardAdministration>();
        services.AddHostedService<CategoryReconciliationWorker>();
        services.AddScoped<WardMate.Services.IAM.Application.Commands.IIamEmailSender, IamEmailSender>();
        services.AddScoped<WardMate.Services.IAM.Application.Commands.IPasswordOtpService, PasswordOtpService>();
        services.AddHostedService<WelcomeEmailWorker>();
        services.AddHostedService<AccountSecurityCleanupWorker>();
        services.AddScoped<IIdentityStore, IdentityStore>();
        services.AddScoped<WardMate.Services.IAM.Application.Accounts.INotificationRecipients, NotificationRecipients>();
        services.AddScoped<IProfileStore, ProfileStore>();
        services.AddScoped<WardMate.Services.IAM.Application.Profiles.IAvatarStore, AvatarStore>();
        WardMate.Imaging.ImagingServiceExtensions.AddWardMateImaging(services);
        services.AddScoped<ManagementScope>();
        services.AddScoped<WardMate.Services.IAM.Application.Accounts.IUserDirectory, UserDirectory>();
        services.AddScoped<WardMate.Services.IAM.Application.Accounts.IManagementScope>(sp => sp.GetRequiredService<ManagementScope>());
        services.AddScoped<WardMate.Services.IAM.Application.Accounts.IStaffAdministration, StaffAdministration>();
        services.AddScoped<WardMate.Services.IAM.Application.Rbac.IRbacStore, RbacStore>();
        services.AddScoped<WardMate.Services.IAM.Application.Accounts.IAccountStore, AccountStore>();
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        services.AddSingleton<ILoginThrottle, LoginThrottle>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = jwt.Value.ValidationParameters();
                bearer.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        if (!Guid.TryParse(context.Principal?.FindFirst("sub")?.Value, out var userId))
                        {
                            context.Fail("Mã người dùng không hợp lệ.");
                            return;
                        }
                        var store = context.HttpContext.RequestServices.GetRequiredService<IIdentityStore>();
                        var user = await store.FindUser(userId, context.HttpContext.RequestAborted);
                        if (user is null || !user.IsActive || context.Principal?.FindFirst("security_stamp")?.Value != user.SecurityStamp.ToString()) context.Fail("Tài khoản không khả dụng.");
                    }
                };
            });
        services.AddAuthorization();
        return services;
    }
}

