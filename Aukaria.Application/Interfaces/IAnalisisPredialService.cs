using Aukaria.Application.DTOs.Requests;
using Aukaria.Application.DTOs.Responses;

namespace Aukaria.Application.Interfaces;

public interface IAnalisisPredialService
{
    Task<PreAnalisisFmiResponseDto> PreAnalizarFmiAsync(Stream pdfStream, Guid empresaId, CancellationToken cancellationToken = default);
    Task<AnalisisPredialResponseDto> ProcesarAnalisisCtlAsync(SolicitudAnalisisRequestDto solicitud, Stream pdfStream, CancellationToken cancellationToken = default);
    Task<AnalisisPredialResponseDto> ProcesarAnalisisCtlStreamingAsync(
        SolicitudAnalisisRequestDto solicitud,
        Stream pdfStream,
        Func<ProgresoAnalisisDto, Task> onProgreso,
        CancellationToken cancellationToken = default);
    Task<List<AnalisisHistorialItemDto>> ObtenerHistorialAsync(Guid usuarioId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default);
    Task<AnalisisPredialResponseDto?> ObtenerDetallePorIdAsync(Guid analisisId, Guid empresaId, CancellationToken cancellationToken = default, Guid? usuarioId = null);
    Task<ReporteWordDto> DescargarReporteWordAsync(Guid analisisId, Guid empresaId, CancellationToken cancellationToken = default, Guid? usuarioId = null);
    Task<ReporteWordDto> DescargarAnexoTractoWordAsync(Guid analisisId, Guid empresaId, CancellationToken cancellationToken = default, Guid? usuarioId = null);
    Task EnviarReportePorCorreoAsync(Guid analisisId, Guid empresaId, string destinatario, CancellationToken cancellationToken = default, Guid? usuarioId = null);
}