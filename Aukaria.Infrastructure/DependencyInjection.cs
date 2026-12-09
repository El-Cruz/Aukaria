using Aukaria.Application.Interfaces;
using Aukaria.Application.Services;
using Aukaria.Infrastructure.Persistence;
using Aukaria.Infrastructure.Repositories;
using Aukaria.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aukaria.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment = false)
    {
        string connectionString = ObtenerCadenaPostgresValida(configuration, isDevelopment);

        services.AddDbContext<AukariaDbContext>(options =>
            options.UseNpgsql(
                string.IsNullOrWhiteSpace(connectionString)
                    ? "Host=localhost;Port=5432;Database=aukaria_dev;Username=postgres;Password=postgres"
                    : connectionString,
                npgsql => npgsql.EnableRetryOnFailure(
                    maxRetryCount: 3,
                    maxRetryDelay: TimeSpan.FromSeconds(5),
                    errorCodesToAdd: null)));

        services.AddScoped<IPdfExtractorService, PdfExtractorService>();
        services.AddScoped<IDocumentClassifierService, DocumentClassifierService>();
        services.AddSingleton<IAnalisisTelemetry, AnalisisTelemetry>();
        services.AddHttpClient<IClaudeApiService, ClaudeApiService>(client =>
        {
            client.Timeout = TimeSpan.FromMinutes(5);
        });
        services.AddScoped<IDiagnosticoWordGeneratorService, DiagnosticoWordGeneratorService>();
        services.AddScoped<IAnalisisPredialRepository, AnalisisPredialRepository>();
        services.AddScoped<IAnalisisJobRepository, AnalisisJobRepository>();
        services.AddSingleton<IAnalisisJobQueue, AnalisisJobQueue>();
        services.AddScoped<IAnalisisJobService, AnalisisJobService>();
        services.AddScoped<IUsuarioRepository, UsuarioRepository>();
        services.AddSingleton<IOtpStore, InMemoryOtpStore>();
        services.AddHttpClient<IEmailService, EmailService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        return services;
    }

    public static string ObtenerCadenaPostgresValida(IConfiguration configuration, bool isDevelopment = false)
    {
        var rawUrl = Environment.GetEnvironmentVariable("DATABASE_URL")
                     ?? Environment.GetEnvironmentVariable("DATABASE_PRIVATE_URL")
                     ?? Environment.GetEnvironmentVariable("DATABASE_PUBLIC_URL")
                     ?? Environment.GetEnvironmentVariable("POSTGRES_URL")
                     ?? configuration.GetConnectionString("DefaultConnection");

        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return string.Empty;
        }

        rawUrl = rawUrl.Trim();
        if (rawUrl.Contains("localdb", StringComparison.OrdinalIgnoreCase) || rawUrl.Contains("Trusted_Connection", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        NpgsqlConnectionStringBuilder csb;
        if (rawUrl.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
            rawUrl.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var uri = new Uri(rawUrl);
                var userInfo = uri.UserInfo.Split(':');
                var user = userInfo.Length > 0 ? Uri.UnescapeDataString(userInfo[0]) : string.Empty;
                var pass = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty;

                csb = new NpgsqlConnectionStringBuilder
                {
                    Host = uri.Host,
                    Port = uri.Port > 0 ? uri.Port : 5432,
                    Database = uri.AbsolutePath.TrimStart('/'),
                    Username = user,
                    Password = pass
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DB ERROR] Error al parsear URI de PostgreSQL: {ex.Message}");
                return string.Empty;
            }
        }
        else
        {
            try
            {
                csb = new NpgsqlConnectionStringBuilder(rawUrl);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DB ERROR] Error al parsear cadena ADO.NET de PostgreSQL: {ex.Message}");
                return string.Empty;
            }
        }

        bool localHost = EsHostLocal(csb.Host);
        csb.SslMode = isDevelopment && localHost ? SslMode.Prefer : SslMode.Require;
        csb.IncludeErrorDetail = isDevelopment;
        csb.MaxPoolSize = 20;
        csb.ConnectionIdleLifetime = 60;

        return csb.ConnectionString;
    }

    private static bool EsHostLocal(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || host.Equals("::1", StringComparison.OrdinalIgnoreCase);
    }
}
