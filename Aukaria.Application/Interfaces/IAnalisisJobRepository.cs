using Aukaria.Domain.Entities;
using Aukaria.Domain.Enums;

namespace Aukaria.Application.Interfaces;

public interface IAnalisisJobRepository
{
    Task<AnalisisJob?> ObtenerPorIdAsync(Guid jobId, Guid empresaId, CancellationToken ct = default);
    Task<AnalisisJob?> ObtenerPorIdInternoAsync(Guid jobId, CancellationToken ct = default);
    Task<AnalisisJob?> BuscarExistenteIdempotenteAsync(
        Guid empresaId,
        string sha256Archivo,
        PropositoAnalisis proposito,
        string idioma,
        DateTime desdeUtc,
        CancellationToken ct = default);
    Task CrearAsync(AnalisisJob job, CancellationToken ct = default);
    Task ActualizarProgresoAsync(
        Guid jobId,
        EstadoAnalisisJob estado,
        string etapaActual,
        int porcentajeProgreso,
        CancellationToken ct = default);
    Task MarcarCompletadoAsync(Guid jobId, Guid analisisPredialId, CancellationToken ct = default);
    Task MarcarFallidoAsync(
        Guid jobId,
        string errorMensaje,
        int intentos,
        bool reencolarComoPending,
        CancellationToken ct = default);
    Task<List<AnalisisJob>> ObtenerJobsPendientesOHuerfanosAsync(TimeSpan umbralHuerfano, CancellationToken ct = default);
}
