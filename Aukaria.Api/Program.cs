using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Aukaria.Api.Auth;
using Aukaria.Api.Services;
using Aukaria.Application.Interfaces;
using Aukaria.Application.Services;
using Aukaria.Domain.Entities;
using Aukaria.Infrastructure;
using Aukaria.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AukariaProductionCors", policy =>
    {
        var configOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var explicitOrigins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var origin in configOrigins)
        {
            explicitOrigins.Add(origin.TrimEnd('/'));
        }

        if (builder.Environment.IsDevelopment())
        {
            explicitOrigins.Add("http://localhost:5173");
        }

        if (explicitOrigins.Count > 0)
        {
            policy.WithOrigins([.. explicitOrigins])
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        }
    });
});

builder.Configuration.AddEnvironmentVariables();

if (builder.Environment.IsDevelopment())
{
    builder.Configuration.AddUserSecrets<Program>();
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | 
                               Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errores = context.ModelState
                .Where(kv => kv.Value?.Errors.Count > 0)
                .Select(kv => $"{kv.Key}: {kv.Value!.Errors[0].ErrorMessage}");
            return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(
                "Solicitud inválida. " + string.Join(" | ", errores));
        };
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = null;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks();

builder.Services.AddHttpLogging(logging =>
{
    logging.LoggingFields = Microsoft.AspNetCore.HttpLogging.HttpLoggingFields.RequestPath
        | Microsoft.AspNetCore.HttpLogging.HttpLoggingFields.RequestQuery
        | Microsoft.AspNetCore.HttpLogging.HttpLoggingFields.ResponseStatusCode;
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("OtpRateLimit", context =>
    {
        string ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        });
    });
});

builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddScoped<IAnalisisPredialService, AnalisisPredialService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddHostedService<AnalisisJobWorker>();
builder.Services.AddAukariaAuth(builder.Configuration, builder.Environment);

var app = builder.Build();

app.UseForwardedHeaders();

bool runMigrationsOnStartup = string.Equals(
    Environment.GetEnvironmentVariable("RUN_MIGRATIONS_ON_STARTUP"),
    "true",
    StringComparison.OrdinalIgnoreCase);

using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Program");
    if (!runMigrationsOnStartup)
    {
        logger.LogInformation("Migraciones automáticas en el arranque omitidas (RUN_MIGRATIONS_ON_STARTUP != true).");
    }
    else
    {
        bool hayConexionBd = !string.IsNullOrWhiteSpace(
            Aukaria.Infrastructure.DependencyInjection.ObtenerCadenaPostgresValida(app.Configuration, app.Environment.IsDevelopment()));
        var dbContext = scope.ServiceProvider.GetRequiredService<AukariaDbContext>();
        if (!hayConexionBd)
        {
            logger.LogError("No se encontró conexión a la base de datos (ni DATABASE_URL ni ConnectionStrings:DefaultConnection). La base de datos no se inicializó.");
        }
        else
        {
            try
            {
                if (dbContext.Database.CanConnect())
                {
                    dbContext.Database.Migrate();
                    logger.LogInformation("Base de datos conectada y migraciones aplicadas correctamente.");
                }
                else
                {
                    logger.LogError("La base de datos está configurada pero no se pudo conectar. Las migraciones no se aplicaron; la API continuará iniciándose.");
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error al conectar o migrar la base de datos en el arranque. La API continuará iniciándose.");
            }
        }
    }
}

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        context.Response.StatusCode = 500;
        context.Response.ContentType = "application/json";

        var exceptionHandlerPathFeature =
            context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerPathFeature>();
        var ex = exceptionHandlerPathFeature?.Error;

        if (app.Environment.IsDevelopment())
        {
            string detalle = ex?.Message ?? string.Empty;
            var inner = ex?.InnerException;
            while (inner is not null)
            {
                detalle += " | " + inner.Message;
                inner = inner.InnerException;
            }

            await context.Response.WriteAsJsonAsync(new
            {
                error = "Error interno al procesar el análisis predial.",
                detalle,
                tipo = ex?.GetType().Name,
                traceId = context.TraceIdentifier
            });
            return;
        }

        await context.Response.WriteAsJsonAsync(new
        {
            error = "Error interno al procesar la solicitud.",
            traceId = context.TraceIdentifier
        });
    });
});

app.UseCors("AukariaProductionCors");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

if (app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseHttpLogging();

app.UseRouting();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

app.MapGet("/", () => Results.Ok(new { status = "Healthy", service = "Aukaria API .NET 9", timestamp = DateTime.UtcNow }));

app.Run();

public partial class Program { }
