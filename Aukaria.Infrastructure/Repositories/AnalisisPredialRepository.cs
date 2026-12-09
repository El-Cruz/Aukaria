using Aukaria.Application.DTOs.Responses;
using Aukaria.Application.Interfaces;
using Aukaria.Domain.Entities;
using Aukaria.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aukaria.Infrastructure.Repositories;

public sealed class AnalisisPredialRepository : IAnalisisPredialRepository
{
    private readonly AukariaDbContext _context;

    public AnalisisPredialRepository(AukariaDbContext context)
    {
        _context = context;
    }

    public Task<AnalisisPredial?> ObtenerPorIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return _context.AnalisisPrediales
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
    }

    public Task<AnalisisPredial?> ObtenerUltimoPorFmiAsync(string matriculaFmi, Guid empresaId, CancellationToken cancellationToken = default)
    {
        return _context.AnalisisPrediales
            .AsNoTracking()
            .Where(a => a.MatriculaFMI == matriculaFmi && a.EmpresaId == empresaId && !a.Reemplazado)
            .OrderByDescending(a => a.FechaExpedicionCertificado)
            .ThenByDescending(a => a.FechaAnalisis)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<List<AnalisisPredial>> ListarVigentesPorFmiAsync(string matriculaFmi, Guid empresaId, CancellationToken cancellationToken = default)
    {
        return _context.AnalisisPrediales
            .AsNoTracking()
            .Where(a => a.MatriculaFMI == matriculaFmi && a.EmpresaId == empresaId && !a.Reemplazado)
            .OrderByDescending(a => a.FechaExpedicionCertificado)
            .ThenByDescending(a => a.FechaAnalisis)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<AnalisisHistorialItemDto>> ObtenerHistorialPorUsuarioAsync(
        Guid usuarioId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        int paginaSegura = Math.Max(1, page);
        int tamanoSeguro = Math.Clamp(pageSize, 1, 100);

        return await _context.AnalisisPrediales
            .AsNoTracking()
            .Where(a => a.UsuarioId == usuarioId && !a.Reemplazado)
            .OrderByDescending(a => a.FechaAnalisis)
            .Skip((paginaSegura - 1) * tamanoSeguro)
            .Take(tamanoSeguro)
            .Select(a => new AnalisisHistorialItemDto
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
                Idioma = a.Idioma
            })
            .ToListAsync(cancellationToken);
    }

    public async Task AgregarAsync(AnalisisPredial analisis, CancellationToken cancellationToken = default)
    {
        await _context.AnalisisPrediales.AddAsync(analisis, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task GuardarDeduplicacionAsync(
        AnalisisPredial nuevoAnalisis,
        IReadOnlyCollection<Guid> idsAReemplazar,
        Guid reemplazadoPorId,
        CancellationToken cancellationToken = default)
    {
        if (idsAReemplazar.Count == 0)
        {
            await _context.AnalisisPrediales.AddAsync(nuevoAnalisis, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return;
        }

        var strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

            await _context.AnalisisPrediales
                .Where(a => idsAReemplazar.Contains(a.Id))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(a => a.Reemplazado, true)
                    .SetProperty(a => a.ReemplazadoPorId, reemplazadoPorId),
                    cancellationToken);

            await _context.AnalisisPrediales.AddAsync(nuevoAnalisis, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        });
    }
}