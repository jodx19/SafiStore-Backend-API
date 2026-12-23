using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using SafiStore.Api.Data;
using SafiStore.Api.Infrastructure.Exceptions;
using SafiStore.Api.Infrastructure.Services;
using SafiStore.Api.Infrastructure.Services.Ai;
using SafiStore.Api.Models.Domain;
using SafiStore.Api.Filters;

var builder = WebApplication.CreateBuilder(args);

// Environment variables (including __ separators used by IIS/containers) override appsettings.
builder.Configuration.AddEnvironmentVariables();

// Controllers + consistent camelCase JSON; nulls omitted to keep payloads compact.
builder.Services.AddControllers(options =>
    {
        options.Filters.Add<ApiResponseResultFilter>();
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    });

// Consistent RFC 7807 ProblemDetails for model binding / unhandled errors.
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Database: SQL Server with transient-failure retries. Connection string comes from
// ConnectionStrings__DefaultConnection environment variable in production.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString, sqlOptions => sqlOptions.EnableRetryOnFailure(
        maxRetryCount: 3,
        maxRetryDelay: TimeSpan.FromSeconds(10),
        errorNumbersToAdd: null)));

// Identity
builder.Services.AddIdentity<ApplicationUser, IdentityRole<int>>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = false;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequiredLength = 8;

    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// JWT: Secret must come from configuration/environment (JwtSettings__SecretKey or JWT_SECRET).
// Production fails fast when missing or shorter than 32 chars. Development generates an
// ephemeral key so the repository never ships a usable signing secret.
var jwtSecret = builder.Configuration.GetValue<string>("JwtSettings:SecretKey");
if (string.IsNullOrWhiteSpace(jwtSecret))
    jwtSecret = Environment.GetEnvironmentVariable("JWT_SECRET");
if (string.IsNullOrWhiteSpace(jwtSecret))
    jwtSecret = Environment.GetEnvironmentVariable("JwtSettings__SecretKey");

if (string.IsNullOrWhiteSpace(jwtSecret) || jwtSecret.Length < 32)
{
    if (builder.Environment.IsProduction())
    {
        throw new InvalidOperationException(
            "JWT signing key is missing or shorter than 32 characters. Set JwtSettings__SecretKey (or JWT_SECRET).");
    }

    jwtSecret = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
    builder.Configuration["JwtSettings:SecretKey"] = jwtSecret;
    Console.WriteLine("Warning: using an ephemeral development JWT signing key. Set JwtSettings__SecretKey for stable sessions.");
}

var jwtIssuer = builder.Configuration.GetValue<string>("JwtSettings:Issuer") ?? "SafiStoreAPI";
var jwtAudience = builder.Configuration.GetValue<string>("JwtSettings:Audience") ?? "SafiStoreClient";

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
        ValidateIssuer = true,
        ValidIssuer = jwtIssuer,
        ValidateAudience = true,
        ValidAudience = jwtAudience,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero
    };

    options.Events = new JwtBearerEvents
    {
        OnAuthenticationFailed = context =>
        {
            if (context.Exception is SecurityTokenExpiredException)
                context.Response.Headers["Token-Expired"] = "true";
            return Task.CompletedTask;
        }
    };
});

// CORS: explicit origins only (never wildcard with credentials).
var configuredOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
var allowedOrigins = new HashSet<string>(configuredOrigins.Where(o => !string.IsNullOrWhiteSpace(o)), StringComparer.OrdinalIgnoreCase)
{
    "https://safistore.vercel.app"
};
if (builder.Environment.IsDevelopment())
{
    allowedOrigins.Add("http://localhost:4200");
    allowedOrigins.Add("https://localhost:4200");
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("SafiStorePolicy", policy =>
        policy.WithOrigins(allowedOrigins.ToArray())
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials());
});

// Built-in ASP.NET Core rate limiting: global API budget + strict auth and AI-chat limits.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        var payload = JsonSerializer.Serialize(new
        {
            success = false,
            message = "Too many requests. Please slow down and try again shortly.",
            error = new { code = "RATE_LIMITED", message = "Too many requests. Please slow down and try again shortly." },
            timestamp = DateTime.UtcNow
        });
        await context.HttpContext.Response.WriteAsync(payload, ct);
    };

    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(GetClientKey(httpContext), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));

    options.AddPolicy("ai-chat", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(GetClientKey(httpContext), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

static string GetClientKey(HttpContext context) =>
    context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

// Swagger (enabled in Development only; see pipeline below).
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "SafiStore API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Authorization: Bearer {token}",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {{
        new OpenApiSecurityScheme
        {
            Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
        },
        Array.Empty<string>()
    }});
});

// Application services
builder.Services.AddScoped<IJwtService, JwtService>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<ICartService, CartService>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IReviewService, ReviewService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<ICouponService, CouponService>();
builder.Services.AddScoped<IWishlistService, WishlistService>();
builder.Services.AddScoped<IAddressService, AddressService>();
builder.Services.AddScoped<IAdminSummaryService, AdminSummaryService>();

// AI assistant: OpenAI-compatible provider with deterministic database-backed fallback.
builder.Services.Configure<AiAssistantOptions>(builder.Configuration.GetSection(AiAssistantOptions.SectionName));
builder.Services.AddSingleton<AiDiagnosticsState>();
builder.Services.AddScoped<IStoreSnapshotProvider, StoreSnapshotProvider>();
builder.Services.AddScoped<IAiRoleContextProvider, AiRoleContextProvider>();
builder.Services.AddHttpClient<ISafiAiAssistantService, SafiAiAssistantService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(120); // per-request timeout is enforced inside the service
});

builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>();
builder.Services.AddApplicationInsightsTelemetry();

var app = builder.Build();

// Forwarded headers for reverse proxies (IIS, containers).
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "SafiStore API v1");
        c.RoutePrefix = "swagger";
    });
}
else
{
    app.UseHsts();
}

app.UseRouting();
app.UseCors("SafiStorePolicy");
app.UseRateLimiter();

if (!app.Environment.IsDevelopment() || Environment.GetEnvironmentVariable("ENABLE_HTTPS_REDIRECT") == "true")
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";
        var result = JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            timestamp = DateTime.UtcNow,
            service = "SafiStore API",
            version = "1.0.0",
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString(),
                duration = e.Value.Duration.TotalMilliseconds
            })
        });
        await context.Response.WriteAsync(result);
    }
});

app.MapGet("/ping", () => Results.Ok(new
{
    message = "SafiStore API is alive",
    timestamp = DateTime.UtcNow
}));

// Apply migrations and seed reference data on startup. A DB outage is logged but does not
// crash the process, so health checks can still report the problem.
try
{
    using var scope = app.Services.CreateScope();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    logger.LogInformation("Applying database migrations...");
    await db.Database.MigrateAsync();
    logger.LogInformation("Migrations applied successfully.");

    try
    {
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<int>>>();
        await DbSeeder.SeedAsync(db, userManager, roleManager, logger);
        logger.LogInformation("Database seeded successfully.");
    }
    catch (Exception seedEx)
    {
        logger.LogWarning(seedEx, "Database seeding failed. This is non-critical if data already exists.");
    }
}
catch (Exception ex)
{
    var logger = app.Services.GetRequiredService<ILogger<Program>>();
    logger.LogError(ex, "Database migration/seeding failed on startup.");
}

app.Run();

// Exposed for WebApplicationFactory-based integration tests.
public partial class Program { }
