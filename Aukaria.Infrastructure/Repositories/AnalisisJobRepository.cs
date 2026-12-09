using Aukaria.Application.Interfaces;
using Aukaria.Domain.Entities;
using Aukaria.Domain.Enums;
using Aukaria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aukaria.Infrastructure.Repositories;

public sealed class AnalisisJobRepository : IAnalisisJobRepository
{
    private readonly AukariaDbContext _context;

    public AnalisisJobRepository(AukariaDbContext context)
    {
        _context = context;
    }

    public Task<AnalisisJob?> ObtenerPorIdAsync(Guid jobId, Guid empresaId, CancellationToken ct = default)
    {
        return _context.AnalisisJobs
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId && j.EmpresaId == empresaId, ct);
    }

    public Task<AnalisisJob?> ObtenerPorIdInternoAsync(Guid jobId, CancellationToken ct = default)
    {
        return _context.AnalisisJobs
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId, ct);
    }

    public Task<AnalisisJob?> BuscarExistenteIdempotenteAsync(
        Guid empresaId,
        string sha256Archivo,
        PropositoAnalisis proposito,
        string idioma,
        DateTime desdeUtc,
        CancellationToken ct = default)
    {
        return _context.AnalisisJobs
            .AsNoTracking()
            .Where(j => j.EmpresaId == empresaId
                        && j.Sha256Archivo == sha256Archivo
                        && j.Proposito == proposito
                        && j.Idioma == idioma
                        && ((j.Estado == EstadoAnalisisJob.Pending || j.Estado == EstadoAnalisisJob.Processing)
                            || (j.Estado == EstadoAnalisisJob.Completed && j.UpdatedAt >= desdeUtc)))
            .OrderByDescending(j => j.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    public async Task CrearAsync(AnalisisJob job, CancellationToken ct = default)
    {
        await _context.AnalisisJobs.AddAsync(job, ct);
        await _context.SaveChangesAsync(ct);
    }

    public Task ActualizarProgresoAsync(
        Guid jobId,
        EstadoAnalisisJob estado,
        string etapaActual,
        int porcentajeProgreso,
        CancellationToken ct = default)
    {
        DateTime ahora = DateTime.UtcNow;
        return _context.AnalisisJobs
            .Where(j => j.Id == jobId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.Estado, estado)
                .SetProperty(j => j.EtapaActual, etapaActual)
                .SetProperty(j => j.PorcentajeProgreso, porcentajeProgreso)
                .SetProperty(j => j.UpdatedAt, ahora),
                ct);
    }

    public Task MarcarCompletadoAsync(Guid jobId, Guid analisisPredialId, CancellationToken ct = default)
    {
        DateTime ahora = DateTime.UtcNow;
        return _context.AnalisisJobs
            .Where(j => j.Id == jobId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.Estado, EstadoAnalisisJob.Completed)
                .SetProperty(j => j.EtapaActual, "Completado")
                .SetProperty(j => j.PorcentajeProgreso, 100)
                .SetProperty(j => j.AnalisisPredialId, analisisPredialId)
                .SetProperty(j => j.ErrorMensaje, (string?)null)
                .SetProperty(j => j.RutaArchivoTemporal, (string?)null)
                .SetProperty(j => j.UpdatedAt, ahora),
                ct);
    }

    public Task MarcarFallidoAsync(
        Guid jobId,
        string errorMensaje,
        int intentos,
        bool reencolarComoPending,
        CancellationToken ct = default)
    {
        DateTime ahora = DateTime.UtcNow;
        EstadoAnalisisJob estado = reencolarComoPending ? EstadoAnalisisJob.Pending : EstadoAnalisisJob.Failed;
        string etapa = reencolarComoPending ? "Reintentando" : "Fallido";

        return _context.AnalisisJobs
            .Where(j => j.Id == jobId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.Estado, estado)
                .SetProperty(j => j.EtapaActual, etapa)
                .SetProperty(j => j.ErrorMensaje, errorMensaje)
                .SetProperty(j => j.Intentos, intentos)
                .SetProperty(j => j.UpdatedAt, ahora),
                ct);
    }

    public Task<List<AnalisisJob>> ObtenerJobsPendientesOHuerfanosAsync(TimeSpan umbralHuerfano, CancellationToken ct = default)
    {
        DateTime limiteHuerfano = DateTime.UtcNow.Subtract(umbralHuerfano);
        return _context.AnalisisJobs
            .AsNoTracking()
            .Where(j => j.Estado == EstadoAnalisisJob.Pending
                        || (j.Estado == EstadoAnalisisJob.Processing && j.UpdatedAt <= limiteHuerfano))
            .OrderBy(j => j.CreatedAt)
            .ToListAsync(ct);
    }
}
