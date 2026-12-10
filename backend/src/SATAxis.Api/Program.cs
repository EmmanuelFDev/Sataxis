using System.Net;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using SATAxis.Api.Controllers;
using SATAxis.Api.Diagnostics;
using SATAxis.Api.Hubs;
using SATAxis.Api.Middleware;
using SATAxis.Api.OpenApi;
using SATAxis.Api.Security;
using SATAxis.Api.Serialization;
using SATAxis.Api.Services;
using SATAxis.Api.Validation;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using FluentValidation;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Serilog;

if (await SATAxis.Infrastructure.AccountDiscovery.AccountNamePolicyProcessHost.RunIfRequestedAsync(args)) return;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
builder.Host.UseWindowsService(options => options.ServiceName = "SATAxisApi");
var configuration = builder.Configuration;
var isDevelopment = builder.Environment.IsDevelopment();
var swaggerEnabled = isDevelopment && configuration.GetValue("SATAxis:Swagger:Enabled", true);
var managedEndpoint = configuration.GetValue("SATAxis:Transport:ManagedEndpoint", false);
var internalPort = configuration.GetValue("SATAxis:Transport:InternalPort", 5001);
var enforceTransportHttps = configuration.GetValue("SATAxis:Transport:EnforceHttps", false);
X509Certificate2? serverCertificate = null;
if (managedEndpoint)
{
    if (internalPort is < 1 or > 65535)
    {
        throw new InvalidOperationException("SATAxis:Transport:InternalPort must be between 1 and 65535.");
    }
    if (enforceTransportHttps)
    {
        serverCertificate = LoadServerCertificate(configuration["SATAxis:Transport:CertificateThumbprint"]);
    }
}
var configuredLogPath = configuration.GetValue<string>("SATAxis:Logging:ApiLogPath");
var apiLogPath = string.IsNullOrWhiteSpace(configuredLogPath)
    ? Path.Combine(AppContext.BaseDirectory, "logs", "sataxis-api-.log")
    : configuredLogPath;
EnsureWritableLogPath(apiLogPath);
var certificationEvidenceAttachmentMaxFileSizeMb = Math.Clamp(
    configuration.GetValue<int?>("SATAxis:Certification:EvidenceAttachments:MaxFileSizeMb") ?? 50,
    1,
    500);
var certificationEvidenceAttachmentMaxFileBytes = certificationEvidenceAttachmentMaxFileSizeMb * 1024L * 1024L;
var certificationEvidenceAttachmentRequestBytes = certificationEvidenceAttachmentMaxFileBytes + 1024L * 1024L;

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = configuration.GetValue<long?>("SATAxis:Security:MaxRequestBodyBytes")
        ?? 25L * 1024L * 1024L;
    options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(30);
    options.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(2);
    if (managedEndpoint)
    {
        options.Listen(IPAddress.Loopback, internalPort, listenOptions =>
        {
            if (enforceTransportHttps)
            {
                listenOptions.UseHttps(serverCertificate!);
            }
        });
    }
});

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = Math.Max(
        configuration.GetValue<long?>("SATAxis:Security:MaxMultipartBodyBytes") ?? 50L * 1024L * 1024L,
        certificationEvidenceAttachmentRequestBytes);
    options.ValueLengthLimit = 1_048_576;
    options.MultipartHeadersLengthLimit = 32_768;
});

builder.Host.UseSerilog((context, logConfiguration) => logConfiguration
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(
        apiLogPath,
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30,
        shared: true));

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto |
        ForwardedHeaders.XForwardedHost;
    options.ForwardLimit = 1;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
    options.KnownProxies.Add(IPAddress.Loopback);
    options.KnownProxies.Add(IPAddress.IPv6Loopback);
});

var jwtSecretProtector = new ConfigurationSecretProtector(configuration);
builder.Services.Configure<JwtOptions>(configuration.GetSection("Jwt"));
builder.Services.PostConfigure<JwtOptions>(options => options.Secret = jwtSecretProtector.Unprotect(options.Secret));
var jwtOptions = configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
jwtOptions.Secret = jwtSecretProtector.Unprotect(jwtOptions.Secret);
if (string.IsNullOrWhiteSpace(jwtOptions.Secret) || jwtOptions.Secret.Length < 48)
{
    throw new InvalidOperationException("Configure Jwt:Secret / Jwt__Secret with at least 48 characters.");
}
if (string.IsNullOrWhiteSpace(jwtOptions.Issuer) || string.IsNullOrWhiteSpace(jwtOptions.Audience))
{
    throw new InvalidOperationException("Jwt:Issuer and Jwt:Audience are mandatory.");
}
var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Secret));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentSysUserService, CurrentSysUserService>();
builder.Services.AddScoped<IAuthorizationHandler, ResourcePermissionHandler>();
builder.Services.AddScoped<ISysUserIdentityResolver, SysUserIdentityResolver>();
builder.Services.AddSingleton<IJwtTokenFactory, JwtTokenFactory>();
builder.Services.AddSataxisInfrastructure(configuration);
builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = isDevelopment;
    options.MaximumReceiveMessageSize = configuration.GetValue<long?>("SATAxis:Security:SignalRMaxMessageBytes") ?? 256 * 1024;
});
builder.Services.AddSingleton<GovernedOperationsRealtimeNotifier>();
builder.Services.AddSingleton<GovernedOperationsRealtimeConnections>();
builder.Services.AddSingleton<NotificationRealtimeNotifier>();
builder.Services.AddSingleton<ExecutionQueueRealtimeSubscribers>();
builder.Services.AddHostedService<ExecutionQueueRealtimePublisher>();

var configuredOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?.Select(NormalizeCorsOrigin)
    .Where(origin => !string.IsNullOrWhiteSpace(origin))
    .Cast<string>()
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray() ?? Array.Empty<string>();
if (isDevelopment && configuredOrigins.Length == 0)
{
    configuredOrigins = new[] { "http://localhost:5173", "http://localhost:8080" };
}

builder.Services.AddCors(options =>
    options.AddPolicy("frontend", policy => FrontendCorsPolicy.Configure(policy, configuredOrigins)));

builder.Services.AddScoped<IValidator<LoginRequest>, LoginRequestValidator>();
builder.Services.AddScoped<IValidator<SecurityMatrix>, SecurityMatrixValidator>();
builder.Services.AddScoped<IValidator<MatrixTemplateField>, MatrixTemplateFieldValidator>();
builder.Services.AddScoped<FluentValidationActionFilter>();
builder.Services.AddScoped<PublicIdentifierInputResourceFilter>();
builder.Services.AddScoped<PublicIdentifierResponseResultFilter>();

builder.Services.AddDataProtection();
builder.Services.AddSingleton<SATAxis.Api.Security.ReportDownloadLinks>();
builder.Services.AddSingleton<QueryCancellationRegistry>();
builder.Services.AddControllers(options =>
{
    options.SuppressAsyncSuffixInActionNames = false;
    options.Filters.Add<QueryCancellationFilter>(int.MinValue);
    options.Filters.Add<PublicIdentifierInputResourceFilter>();
    options.Filters.Add<PutRequestInputResourceFilter>();
    options.Filters.Add<ModelSubmissionFilter>();
    options.Filters.Add<PublicIdentifierResponseResultFilter>();
    options.Filters.Add<FluentValidationActionFilter>();
}).AddJsonOptions(options =>
{
    options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    options.JsonSerializerOptions.MaxDepth = 64;
}).ConfigureApiBehaviorOptions(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var hasMalformedPublicIdentifier = context.ActionDescriptor.Parameters
            .Where(parameter => parameter.ParameterType == typeof(Guid) || parameter.ParameterType == typeof(Guid?))
            .Any(parameter =>
                context.RouteData.Values.TryGetValue(parameter.Name, out var routeValue)
                && !Guid.TryParse(routeValue?.ToString(), out _));

        if (hasMalformedPublicIdentifier)
        {
            return new BadRequestObjectResult(new ProblemDetails
            {
                Title = "El identificador público no es válido.",
                Detail = "Use un GUID válido para identificar el recurso solicitado.",
                Status = StatusCodes.Status400BadRequest,
                Type = "about:blank",
                Instance = context.HttpContext.Request.Path
            });
        }

        if (context.ActionDescriptor.Parameters.Any(parameter => UpdateRequestValidation.IsTypedUpdate(parameter.ParameterType)))
        {
            return new BadRequestObjectResult(UpdateRequestValidation.CreateProblem(context));
        }

        return new BadRequestObjectResult(new ValidationProblemDetails(context.ModelState)
        {
            Title = "La solicitud contiene datos inválidos.",
            Status = StatusCodes.Status400BadRequest,
            Type = "about:blank",
            Instance = context.HttpContext.Request.Path
        });
    };
});

var requireHttpsMetadata = configuration.GetValue("Jwt:RequireHttpsMetadata", !isDevelopment);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = requireHttpsMetadata;
        options.SaveToken = false;
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = signingKey,
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = SysUserSessionValidation.ValidateAsync,
            OnMessageReceived = async context =>
            {
                context.Token = SignalRHubQueryToken.Read(context.Request)
                    ?? await context.HttpContext.RequestServices.GetRequiredService<SATAxis.Api.Security.ReportDownloadLinks>().ReadBearerAsync(context.Request);
            },
            OnChallenge = context =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, DetailedAuthorizationMiddlewareResultHandler>();

builder.Services.AddHealthChecks();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "application/problem+json";
        context.HttpContext.Response.Headers.RetryAfter = "60";
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            type = "about:blank",
            title = "Demasiadas solicitudes",
            status = StatusCodes.Status429TooManyRequests,
            detail = "Espere unos segundos antes de volver a intentar.",
            correlationId = context.HttpContext.TraceIdentifier
        }, cancellationToken);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        RateLimitPartition.GetSlidingWindowLimiter(
            partitionKey: ClientPartitionKey(httpContext),
            factory: _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = configuration.GetValue("SATAxis:RateLimit:PermitLimit", 600),
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 25,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                AutoReplenishment = true
            }));

    SATAxis.Api.Security.ReportRequestLimits.Configure(options, configuration);

    options.AddPolicy("login", httpContext =>
        RateLimitPartition.GetSlidingWindowLimiter(
            partitionKey: RemoteAddress(httpContext),
            factory: _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = configuration.GetValue("SATAxis:RateLimit:LoginPermitLimit", 10),
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                AutoReplenishment = true
            }));

    options.AddPolicy("health", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: RemoteAddress(httpContext),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "SATAxis API",
        Version = "v1",
        Description = "SATAxis Enterprise: gobierno y certificación transparente de accesos."
    });
    options.CustomSchemaIds(PartialUpdateOpenApiSchemaFilter.SchemaId);
    options.SchemaFilter<PublicIdentifierOpenApiSchemaFilter>();
    options.SchemaFilter<PartialUpdateOpenApiSchemaFilter>();
    options.OperationFilter<PartialUpdateOpenApiOperationFilter>();
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Bearer {token}"
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

var app = builder.Build();
app.Logger.LogInformation("SATAxis API inició y validó la escritura del log operativo en {ApiLogPath}.", apiLogPath);

app.UseForwardedHeaders();
app.UseMiddleware<QueryCancellationMiddleware>();
app.UseMiddleware<ErrorHandlingMiddleware>();
app.Use(async (context, next) =>
{
    if (HttpMethods.IsPost(context.Request.Method)
        && context.Request.Path.Value?.EndsWith("/annotations", StringComparison.OrdinalIgnoreCase) == true)
    {
        var requestSize = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (requestSize is { IsReadOnly: false })
        {
            requestSize.MaxRequestBodySize = certificationEvidenceAttachmentRequestBytes;
        }
    }
    await next();
});
app.Use(async (context, next) =>
{
    var incomingCorrelationId = context.Request.Headers["X-Correlation-ID"].FirstOrDefault();
    if (!string.IsNullOrWhiteSpace(incomingCorrelationId)
        && incomingCorrelationId.Length <= 128
        && incomingCorrelationId.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.'))
    {
        context.TraceIdentifier = incomingCorrelationId;
    }

    context.Response.Headers["X-Correlation-ID"] = context.TraceIdentifier;
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
    context.Response.Headers["X-Permitted-Cross-Domain-Policies"] = "none";
    context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-site";
    context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";

    if (!context.Request.Path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
    }
    // Las respuestas de la API contienen información de identidades, accesos y auditoría.
    // Nunca deben quedar almacenadas por proxies o por el navegador.
    if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers.Expires = "0";
    }
    if (context.Request.IsHttps)
    {
        context.Response.Headers["Strict-Transport-Security"] = "max-age=31536000";
    }

    await next();
});

if (configuration.GetValue("SATAxis:Security:RedirectHttpToHttps", false))
{
    app.UseHttpsRedirection();
}

app.UseCors("frontend");
app.UseAuthentication();
app.UseMiddleware<CurrentSysUserResolutionMiddleware>();
app.UseMiddleware<RequestAuditMiddleware>();
// El particionado por usuario requiere que la identidad JWT ya esté resuelta.
app.UseRateLimiter();
app.UseAuthorization();

if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers().ApplyResourcePermissions();
app.MapHub<ExecutionQueueHub>("/api/hubs/executionqueue");
app.MapHub<GovernedOperationsHub>("/api/hubs/governedoperations", options => options.CloseOnAuthenticationExpiration = true);
app.MapHealthChecks("/health").AllowAnonymous().RequireRateLimiting("health");
app.MapGet("/api/health", () => Results.Ok(new
{
    status = "OK",
    service = "SATAxis API",
    version = ProductVersion.Current,
    utc = DateTimeOffset.UtcNow
})).AllowAnonymous().RequireRateLimiting("health");
// Liveness público: confirma únicamente que el proceso responde. No revela el estado de SQL Server.
app.MapGet("/api/health/ping", () => Results.Ok(new
{
    status = "OK",
    service = "SATAxis API",
    version = ProductVersion.Current,
    utc = DateTimeOffset.UtcNow
})).AllowAnonymous().RequireRateLimiting("health");

// Readiness autenticado: utilizado por operadores y diagnósticos internos.
app.MapGet("/api/health/readiness", async (IDatabaseLifecycleService database, CancellationToken cancellationToken) =>
{
    var canConnect = await database.CanConnectAsync(cancellationToken);
    return canConnect
        ? Results.Ok(new
        {
            status = "Ready",
            service = "SATAxis API",
            version = ProductVersion.Current,
            database = "OK",
            utc = DateTimeOffset.UtcNow
        })
        : Results.Problem(
            title: "SATAxis no está listo",
            detail: "La API responde, pero SQL Server no está disponible.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
}).RequireAuthorization().RequireRateLimiting("health");

// El instalador activa este paso una sola vez para crear/actualizar el catálogo
// técnico y el administrador de bootstrap. En reinicios ordinarios se omiten
// migraciones y seed para evitar arranques en frío innecesarios.
var initializeOnStartup = configuration.GetValue("SATAxis:Api:InitializeDatabaseOnStartup", false)
                          || !string.IsNullOrWhiteSpace(configuration["SATAxis:SeedPassword"])
                          || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SATAXIS_SEED_PASSWORD"));
if (initializeOnStartup)
{
    await using var scope = app.Services.CreateAsyncScope();
    var initializer = scope.ServiceProvider.GetRequiredService<IPlatformInitializationService>();
    await initializer.InitializeAsync(app.Lifetime.ApplicationStopping);
}

try
{
    app.Run();
}
finally
{
    serverCertificate?.Dispose();
}

static X509Certificate2 LoadServerCertificate(
    string? configuredThumbprint
)
{
    var thumbprint = new string((configuredThumbprint ?? string.Empty)
        .Where(Uri.IsHexDigit)
        .ToArray())
        .ToUpperInvariant();
    if (string.IsNullOrWhiteSpace(thumbprint))
    {
        throw new InvalidOperationException("SATAxis:Transport:CertificateThumbprint is mandatory for managed HTTPS.");
    }

    using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
    store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
    var matches = store.Certificates
        .Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false)
        .Cast<X509Certificate2>()
        .ToArray();
    if (matches.Length != 1)
    {
        throw new InvalidOperationException($"Expected exactly one LocalMachine/My certificate with thumbprint {thumbprint}; found {matches.Length}.");
    }

    var certificate = matches[0];
    var now = DateTime.Now;
    if (!certificate.HasPrivateKey || now < certificate.NotBefore || now > certificate.NotAfter)
    {
        throw new InvalidOperationException($"Certificate {thumbprint} is missing its private key or is outside its validity period.");
    }
    return certificate;
}

static void EnsureWritableLogPath(
    string logPath
)
{
    var fullPath = Path.GetFullPath(logPath);
    var directory = Path.GetDirectoryName(fullPath);
    if (string.IsNullOrWhiteSpace(directory))
    {
        throw new InvalidOperationException("La ruta configurada para el log de la API no contiene un directorio válido.");
    }

    Directory.CreateDirectory(directory);
    var probePath = Path.Combine(directory, $".sataxis-api-log-probe-{Guid.NewGuid():N}.tmp");
    try
    {
        using var probe = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        probe.WriteByte(0);
    }
    catch (Exception ex)
    {
        throw new InvalidOperationException($"La identidad del servicio SATAxis API no puede escribir en el directorio de logs '{directory}'.", ex);
    }
    finally
    {
        try
        {
            if (File.Exists(probePath))
            {
                File.Delete(probePath);
            }
        }
        catch
        {
            // El archivo de prueba no contiene información sensible y se reemplaza en el siguiente arranque.
        }
    }
}

static string? NormalizeCorsOrigin(
    string? configured
)
{
    if (string.IsNullOrWhiteSpace(configured))
    {
        return null;
    }
    var clean = configured.Trim();
    if (clean.Contains('*', StringComparison.Ordinal))
    {
        return null;
    }
    if (!Uri.TryCreate(clean, UriKind.Absolute, out var uri))
    {
        return null;
    }
    if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
    {
        return null;
    }
    // CORS trabaja con orígenes (esquema + host + puerto), nunca con rutas.
    // Esto permite aceptar una URL de UI como https://servidor/SATAxis sin
    // generar una política inválida en ASP.NET Core.
    return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
}

static string ClientPartitionKey(
    HttpContext context
)
{
    if (context.User.Identity?.IsAuthenticated == true)
    {
        return "user:" + (context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                           ?? context.User.Identity.Name
                           ?? "authenticated");
    }
    return "ip:" + RemoteAddress(context);
}

static string RemoteAddress(
    HttpContext context
)
{
    var address = context.Connection.RemoteIpAddress;
    if (address is null)
    {
        return "unknown";
    }
    if (address.IsIPv4MappedToIPv6)
    {
        address = address.MapToIPv4();
    }
    return address.ToString();
}

public partial class Program { }
