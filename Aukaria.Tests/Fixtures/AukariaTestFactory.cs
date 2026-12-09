using Aukaria.Application.DTOs.Responses;
using Aukaria.Application.Interfaces;
using Aukaria.Application.Services;
using Aukaria.Domain.Entities;
using Aukaria.Domain.Enums;
using Aukaria.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aukaria.Tests.Fixtures;

public class AukariaTestFactory : WebApplicationFactory<Program>
{
    public bool NeonConectado { get; private set; }
    public string MensajeDiagnosticoNeon { get; private set; } = string.Empty;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:Jwt:Secret"] = "DevTestSecret_AlMenos256BitsParaTesting_1234567890",
                ["Claude:ApiKey"] = "sk-ant-api03-test-mock-key-for-smoke-test-only",
                ["Cors:AllowedOrigins"] = "http://localhost:5173"
            });
        });

        builder.ConfigureServices(services =>
        {
            // Verificamos si la base de datos real puede conectarse
            using var tempProvider = services.BuildServiceProvider();
            var config = tempProvider.GetRequiredService<IConfiguration>();
            var dbCadena = Aukaria.Infrastructure.DependencyInjection.ObtenerCadenaPostgresValida(config);

            bool conexionExitosa = false;
            if (!string.IsNullOrWhiteSpace(dbCadena))
            {
                try
                {
                    using var testDbContext = new AukariaDbContext(
                        new DbContextOptionsBuilder<AukariaDbContext>()
                            .UseNpgsql(dbCadena)
                            .Options);

                    if (testDbContext.Database.CanConnect())
                    {
                        conexionExitosa = true;
                        NeonConectado = true;
                        MensajeDiagnosticoNeon = "Conexión a Neon PostgreSQL verificada exitosamente.";
                    }
                }
                catch (Exception ex)
                {
                    MensajeDiagnosticoNeon = $"Cadena configurada pero fallo de handshake: {ex.Message}";
                }
            }
            else
            {
                MensajeDiagnosticoNeon = "Cadena de conexión Neon no configurada en entorno local (DATABASE_URL o ConnectionStrings:DefaultConnection).";
            }

            // Si no hay base de datos activa, reemplazamos el repositorio por un mock seguro para permitir smoke testing del pipeline
            if (!conexionExitosa)
            {
                var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(IAnalisisPredialRepository));
                if (descriptor != null)
                {
                    services.Remove(descriptor);
                }
                services.AddScoped<IAnalisisPredialRepository, InMemoryTestAnalisisPredialRepository>();

                var jobDescriptor = services.SingleOrDefault(d => d.ServiceType == typeof(IAnalisisJobRepository));
                if (jobDescriptor != null)
                {
                    services.Remove(jobDescriptor);
                }
                services.AddSingleton<IAnalisisJobRepository, InMemoryTestAnalisisJobRepository>();
            }
        });
    }
}

public sealed class InMemoryTestAnalisisPredialRepository : IAnalisisPredialRepository
{
    private readonly List<AnalisisPredial> _storage = new();
    private readonly List<UsuarioAnalisisAcceso> _accesos = new();

    public Task<AnalisisPredial?> ObtenerPorIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_storage.FirstOrDefault(a => a.Id == id));
    }

    public Task<AnalisisPredial?> ObtenerUltimoPorFmiAsync(string matriculaFmi, Guid empresaId, CancellationToken cancellationToken = default)
    {
        string fmiNorm = FolioTextoHelper.NormalizarFmi(matriculaFmi);
        return Task.FromResult(_storage
            .Where(a => a.MatriculaFMI == fmiNorm && !a.Reemplazado)
            .OrderByDescending(a => a.FechaExpedicionCertificado)
            .ThenByDescending(a => a.FechaAnalisis)
            .FirstOrDefault());
    }

    public Task<List<AnalisisPredial>> ListarVigentesPorFmiAsync(string matriculaFmi, Guid empresaId, CancellationToken cancellationToken = default)
    {
        string fmiNorm = FolioTextoHelper.NormalizarFmi(matriculaFmi);
        return Task.FromResult(_storage
            .Where(a => a.MatriculaFMI == fmiNorm && !a.Reemplazado)
            .OrderByDescending(a => a.FechaExpedicionCertificado)
            .ThenByDescending(a => a.FechaAnalisis)
            .ToList());
    }

    public Task<List<AnalisisHistorialItemDto>> ObtenerHistorialPorUsuarioAsync(
        Guid usuarioId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        int paginaSegura = Math.Max(1, page);
        int tamanoSeguro = Math.Clamp(pageSize, 1, 100);

        var items = (
            from acc in _accesos
            join a in _storage on acc.AnalisisPredialId equals a.Id
            where acc.UsuarioId == usuarioId && !a.Reemplazado
            orderby (acc.FechaUltimaActualizacionUtc ?? a.FechaAnalisis) descending
            select new AnalisisHistorialItemDto
            {
                Id = a.Id,
                MatriculaFMI = a.MatriculaFMI,
                ORIP = a.ORIP,
                NombrePredio = a.NombrePredio,
                Proposito = a.Proposito,
                TipoDocumento = a.TipoDocumento,
                Viabilidad = a.Viabilidad,
                FechaAnalisis = a.FechaAnalisis,
                FechaExpedicionCertificado = a.FechaExpedicionCertificado,
                Idioma = a.Idioma,
                ActualizadoPorOtroUsuario = acc.ActualizadoPorOtroUsuario,
                FechaUltimaActualizacionUtc = acc.FechaUltimaActualizacionUtc
            })
            .Skip((paginaSegura - 1) * tamanoSeguro)
            .Take(tamanoSeguro)
            .ToList();

        return Task.FromResult(items);
    }

    public Task<bool> UsuarioTieneAccesoAsync(Guid analisisId, Guid usuarioId, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_accesos.Any(u => u.AnalisisPredialId == analisisId && u.UsuarioId == usuarioId));
    }

    public Task RegistrarAccesoUsuarioAsync(
        Guid usuarioId,
        Guid empresaId,
        string matriculaFmi,
        Guid analisisPredialId,
        CancellationToken cancellationToken = default)
    {
        string fmiNorm = FolioTextoHelper.NormalizarFmi(matriculaFmi);
        DateTime ahora = DateTime.UtcNow;

        var existente = !string.IsNullOrWhiteSpace(fmiNorm)
            ? _accesos.FirstOrDefault(u => u.UsuarioId == usuarioId && u.MatriculaFMI == fmiNorm)
            : _accesos.FirstOrDefault(u => u.UsuarioId == usuarioId && u.AnalisisPredialId == analisisPredialId);

        if (existente is not null)
        {
            existente.EmpresaId = empresaId;
            existente.AnalisisPredialId = analisisPredialId;
            existente.UltimoAccesoUtc = ahora;
            return Task.CompletedTask;
        }

        _accesos.Add(new UsuarioAnalisisAcceso
        {
            Id = Guid.NewGuid(),
            UsuarioId = usuarioId,
            EmpresaId = empresaId,
            MatriculaFMI = fmiNorm,
            AnalisisPredialId = analisisPredialId,
            PrimerAccesoUtc = ahora,
            UltimoAccesoUtc = ahora
        });
        return Task.CompletedTask;
    }

    public Task AgregarAsync(AnalisisPredial analisis, CancellationToken cancellationToken = default)
    {
        analisis.MatriculaFMI = FolioTextoHelper.NormalizarFmi(analisis.MatriculaFMI);
        _storage.Add(analisis);
        return Task.CompletedTask;
    }

    public Task GuardarDeduplicacionAsync(
        AnalisisPredial nuevoAnalisis,
        IReadOnlyCollection<Guid> idsAReemplazar,
        Guid reemplazadoPorId,
        CancellationToken cancellationToken = default)
    {
        string fmiNorm = FolioTextoHelper.NormalizarFmi(nuevoAnalisis.MatriculaFMI);
        nuevoAnalisis.MatriculaFMI = fmiNorm;
        DateTime ahora = DateTime.UtcNow;

        foreach (var item in _storage.Where(a => idsAReemplazar.Contains(a.Id)))
        {
            item.Reemplazado = true;
            item.ReemplazadoPorId = reemplazadoPorId;
        }

        if (!nuevoAnalisis.Reemplazado && !string.IsNullOrWhiteSpace(fmiNorm))
        {
            foreach (var item in _storage.Where(a => a.MatriculaFMI == fmiNorm && !a.Reemplazado && a.Id != nuevoAnalisis.Id))
            {
                item.Reemplazado = true;
                item.ReemplazadoPorId = nuevoAnalisis.Id;
            }
        }

        _storage.Add(nuevoAnalisis);

        Guid vigenteId = nuevoAnalisis.Reemplazado && nuevoAnalisis.ReemplazadoPorId.HasValue
            ? nuevoAnalisis.ReemplazadoPorId.Value
            : nuevoAnalisis.Id;

        if (!string.IsNullOrWhiteSpace(fmiNorm))
        {
            if (!nuevoAnalisis.Reemplazado)
            {
                foreach (var acc in _accesos.Where(u => u.MatriculaFMI == fmiNorm && u.UsuarioId != nuevoAnalisis.UsuarioId))
                {
                    acc.AnalisisPredialId = vigenteId;
                    acc.ActualizadoPorOtroUsuario = true;
                    acc.FechaUltimaActualizacionUtc = ahora;
                }
            }

            var propio = _accesos.FirstOrDefault(u => u.UsuarioId == nuevoAnalisis.UsuarioId && u.MatriculaFMI == fmiNorm);
            if (propio is not null)
            {
                propio.EmpresaId = nuevoAnalisis.EmpresaId;
                propio.AnalisisPredialId = vigenteId;
                propio.UltimoAccesoUtc = ahora;
                propio.ActualizadoPorOtroUsuario = false;
                propio.FechaUltimaActualizacionUtc = ahora;
            }
            else
            {
                _accesos.Add(new UsuarioAnalisisAcceso
                {
                    Id = Guid.NewGuid(),
                    UsuarioId = nuevoAnalisis.UsuarioId,
                    EmpresaId = nuevoAnalisis.EmpresaId,
                    MatriculaFMI = fmiNorm,
                    AnalisisPredialId = vigenteId,
                    PrimerAccesoUtc = ahora,
                    UltimoAccesoUtc = ahora
                });
            }
        }
        else
        {
            _accesos.Add(new UsuarioAnalisisAcceso
            {
                Id = Guid.NewGuid(),
                UsuarioId = nuevoAnalisis.UsuarioId,
                EmpresaId = nuevoAnalisis.EmpresaId,
                MatriculaFMI = string.Empty,
                AnalisisPredialId = vigenteId,
                PrimerAccesoUtc = ahora,
                UltimoAccesoUtc = ahora
            });
        }

        return Task.CompletedTask;
    }
}

public sealed class InMemoryTestAnalisisJobRepository : IAnalisisJobRepository
{
    private readonly List<AnalisisJob> _jobs = new();

    public Task<AnalisisJob?> ObtenerPorIdAsync(Guid jobId, Guid empresaId, CancellationToken ct = default)
    {
        lock (_jobs)
        {
            return Task.FromResult(_jobs.FirstOrDefault(j => j.Id == jobId && j.EmpresaId == empresaId));
        }
    }

    public Task<AnalisisJob?> ObtenerPorIdInternoAsync(Guid jobId, CancellationToken ct = default)
    {
        lock (_jobs)
        {
            return Task.FromResult(_jobs.FirstOrDefault(j => j.Id == jobId));
        }
    }

    public Task<AnalisisJob?> BuscarExistenteIdempotenteAsync(
        Guid empresaId,
        string sha256Archivo,
        PropositoAnalisis proposito,
        string idioma,
        DateTime desdeUtc,
        CancellationToken ct = default)
    {
        lock (_jobs)
        {
            return Task.FromResult(_jobs.FirstOrDefault(j =>
                j.EmpresaId == empresaId
                && j.Sha256Archivo == sha256Archivo
                && j.Proposito == proposito
                && j.Idioma == idioma
                && ((j.Estado is EstadoAnalisisJob.Pending or EstadoAnalisisJob.Processing)
                    || (j.Estado == EstadoAnalisisJob.Completed && j.UpdatedAt >= desdeUtc))));
        }
    }

    public Task CrearAsync(AnalisisJob job, CancellationToken ct = default)
    {
        lock (_jobs)
        {
            _jobs.Add(job);
        }
        return Task.CompletedTask;
    }

    public Task ActualizarProgresoAsync(Guid jobId, EstadoAnalisisJob estado, string etapaActual, int porcentajeProgreso, CancellationToken ct = default) =>
        Task.CompletedTask;

    public Task MarcarCompletadoAsync(Guid jobId, Guid analisisPredialId, CancellationToken ct = default) =>
        Task.CompletedTask;

    public Task MarcarFallidoAsync(Guid jobId, string errorMensaje, int intentos, bool reencolarComoPending, CancellationToken ct = default) =>
        Task.CompletedTask;

    public Task<List<AnalisisJob>> ObtenerJobsPendientesOHuerfanosAsync(TimeSpan umbralHuerfano, CancellationToken ct = default) =>
        Task.FromResult(new List<AnalisisJob>());
}
