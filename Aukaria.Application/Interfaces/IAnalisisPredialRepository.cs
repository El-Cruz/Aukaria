using Aukaria.Application.DTOs.Responses;
using Aukaria.Domain.Entities;

namespace Aukaria.Application.Interfaces;

public interface IAnalisisPredialRepository
{
    Task<AnalisisPredial?> ObtenerPorIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<AnalisisPredial?> ObtenerUltimoPorFmiAsync(string matriculaFmi, Guid empresaId, CancellationToken cancellationToken = default);
    Task<List<AnalisisPredial>> ListarVigentesPorFmiAsync(string matriculaFmi, Guid empresaId, CancellationToken cancellationToken = default);
    Task<List<AnalisisHistorialItemDto>> ObtenerHistorialPorUsuarioAsync(Guid usuarioId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default);
    Task<bool> UsuarioTieneAccesoAsync(Guid analisisId, Guid usuarioId, CancellationToken cancellationToken = default);
    Task RegistrarAccesoUsuarioAsync(Guid usuarioId, Guid empresaId, string matriculaFmi, Guid analisisPredialId, CancellationToken cancellationToken = default);
    Task AgregarAsync(AnalisisPredial analisis, CancellationToken cancellationToken = default);
    Task GuardarDeduplicacionAsync(
        AnalisisPredial nuevoAnalisis,
        IReadOnlyCollection<Guid> idsAReemplazar,
        Guid reemplazadoPorId,
        CancellationToken cancellationToken = default);
}