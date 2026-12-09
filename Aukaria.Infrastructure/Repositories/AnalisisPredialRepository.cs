using Aukaria.Application.DTOs.Responses;
using Aukaria.Application.Interfaces;
using Aukaria.Application.Services;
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
        string fmiNorm = FolioTextoHelper.NormalizarFmi(matriculaFmi);
        return _context.AnalisisPrediales
            .AsNoTracking()
            .Where(a => a.MatriculaFMI == fmiNorm && !a.Reemplazado)
            .OrderByDescending(a => a.FechaExpedicionCertificado)
            .ThenByDescending(a => a.FechaAnalisis)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<List<AnalisisPredial>> ListarVigentesPorFmiAsync(string matriculaFmi, Guid empresaId, CancellationToken cancellationToken = default)
    {
        string fmiNorm = FolioTextoHelper.NormalizarFmi(matriculaFmi);
        return _context.AnalisisPrediales
            .AsNoTracking()
            .Where(a => a.MatriculaFMI == fmiNorm && !a.Reemplazado)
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

        return await (
            from acc in _context.UsuarioAnalisisAccesos.AsNoTracking()
            join a in _context.AnalisisPrediales.AsNoTracking() on acc.AnalisisPredialId equals a.Id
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
            .ToListAsync(cancellationToken);
    }

    public Task<bool> UsuarioTieneAccesoAsync(Guid analisisId, Guid usuarioId, CancellationToken cancellationToken = default)
    {
        return _context.UsuarioAnalisisAccesos
            .AsNoTracking()
            .AnyAsync(u => u.AnalisisPredialId == analisisId && u.UsuarioId == usuarioId, cancellationToken);
    }

    public async Task RegistrarAccesoUsuarioAsync(
        Guid usuarioId,
        Guid empresaId,
        string matriculaFmi,
        Guid analisisPredialId,
        CancellationToken cancellationToken = default)
    {
        string fmiNorm = FolioTextoHelper.NormalizarFmi(matriculaFmi);
        DateTime ahora = DateTime.UtcNow;

        UsuarioAnalisisAcceso? existente = !string.IsNullOrWhiteSpace(fmiNorm)
            ? await _context.UsuarioAnalisisAccesos
                .FirstOrDefaultAsync(u => u.UsuarioId == usuarioId && u.MatriculaFMI == fmiNorm, cancellationToken)
            : await _context.UsuarioAnalisisAccesos
                .FirstOrDefaultAsync(u => u.UsuarioId == usuarioId && u.AnalisisPredialId == analisisPredialId, cancellationToken);

        if (existente is not null)
        {
            existente.EmpresaId = empresaId;
            existente.AnalisisPredialId = analisisPredialId;
            existente.UltimoAccesoUtc = ahora;
            await _context.SaveChangesAsync(cancellationToken);
            return;
        }

        await _context.UsuarioAnalisisAccesos.AddAsync(new UsuarioAnalisisAcceso
        {
            Id = Guid.NewGuid(),
            UsuarioId = usuarioId,
            EmpresaId = empresaId,
            MatriculaFMI = fmiNorm,
            AnalisisPredialId = analisisPredialId,
            PrimerAccesoUtc = ahora,
            UltimoAccesoUtc = ahora,
            ActualizadoPorOtroUsuario = false,
            FechaUltimaActualizacionUtc = null
        }, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task AgregarAsync(AnalisisPredial analisis, CancellationToken cancellationToken = default)
    {
        analisis.MatriculaFMI = FolioTextoHelper.NormalizarFmi(analisis.MatriculaFMI);
        await _context.AnalisisPrediales.AddAsync(analisis, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task GuardarDeduplicacionAsync(
        AnalisisPredial nuevoAnalisis,
        IReadOnlyCollection<Guid> idsAReemplazar,
        Guid reemplazadoPorId,
        CancellationToken cancellationToken = default)
    {
        string fmiNorm = FolioTextoHelper.NormalizarFmi(nuevoAnalisis.MatriculaFMI);
        nuevoAnalisis.MatriculaFMI = fmiNorm;

        var strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            DateTime ahora = DateTime.UtcNow;

            if (idsAReemplazar.Count > 0)
            {
                await _context.AnalisisPrediales
                    .Where(a => idsAReemplazar.Contains(a.Id))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(a => a.Reemplazado, true)
                        .SetProperty(a => a.ReemplazadoPorId, reemplazadoPorId),
                        cancellationToken);
            }

            if (!nuevoAnalisis.Reemplazado && !string.IsNullOrWhiteSpace(fmiNorm))
            {
                await _context.AnalisisPrediales
                    .Where(a => a.MatriculaFMI == fmiNorm && !a.Reemplazado && a.Id != nuevoAnalisis.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(a => a.Reemplazado, true)
                        .SetProperty(a => a.ReemplazadoPorId, nuevoAnalisis.Id),
                        cancellationToken);
            }

            await _context.AnalisisPrediales.AddAsync(nuevoAnalisis, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);

            Guid analisisVigenteId = nuevoAnalisis.Reemplazado && nuevoAnalisis.ReemplazadoPorId.HasValue
                ? nuevoAnalisis.ReemplazadoPorId.Value
                : nuevoAnalisis.Id;

            if (!string.IsNullOrWhiteSpace(fmiNorm))
            {
                if (!nuevoAnalisis.Reemplazado)
                {
                    await _context.UsuarioAnalisisAccesos
                        .Where(u => u.MatriculaFMI == fmiNorm && u.UsuarioId != nuevoAnalisis.UsuarioId)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(u => u.AnalisisPredialId, analisisVigenteId)
                            .SetProperty(u => u.ActualizadoPorOtroUsuario, true)
                            .SetProperty(u => u.FechaUltimaActualizacionUtc, ahora),
                            cancellationToken);
                }

                UsuarioAnalisisAcceso? accesoPropio = await _context.UsuarioAnalisisAccesos
                    .FirstOrDefaultAsync(u => u.UsuarioId == nuevoAnalisis.UsuarioId && u.MatriculaFMI == fmiNorm, cancellationToken);

                if (accesoPropio is not null)
                {
                    accesoPropio.EmpresaId = nuevoAnalisis.EmpresaId;
                    accesoPropio.AnalisisPredialId = analisisVigenteId;
                    accesoPropio.UltimoAccesoUtc = ahora;
                    accesoPropio.ActualizadoPorOtroUsuario = false;
                    accesoPropio.FechaUltimaActualizacionUtc = ahora;
                }
                else
                {
                    await _context.UsuarioAnalisisAccesos.AddAsync(new UsuarioAnalisisAcceso
                    {
                        Id = Guid.NewGuid(),
                        UsuarioId = nuevoAnalisis.UsuarioId,
                        EmpresaId = nuevoAnalisis.EmpresaId,
                        MatriculaFMI = fmiNorm,
                        AnalisisPredialId = analisisVigenteId,
                        PrimerAccesoUtc = ahora,
                        UltimoAccesoUtc = ahora,
                        ActualizadoPorOtroUsuario = false,
                        FechaUltimaActualizacionUtc = null
                    }, cancellationToken);
                }
            }
            else
            {
                await _context.UsuarioAnalisisAccesos.AddAsync(new UsuarioAnalisisAcceso
                {
                    Id = Guid.NewGuid(),
                    UsuarioId = nuevoAnalisis.UsuarioId,
                    EmpresaId = nuevoAnalisis.EmpresaId,
                    MatriculaFMI = string.Empty,
                    AnalisisPredialId = analisisVigenteId,
                    PrimerAccesoUtc = ahora,
                    UltimoAccesoUtc = ahora,
                    ActualizadoPorOtroUsuario = false,
                    FechaUltimaActualizacionUtc = null
                }, cancellationToken);
            }

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }
}