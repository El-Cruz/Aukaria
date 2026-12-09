using Aukaria.Application.DTOs.Requests;
using Aukaria.Application.DTOs.Responses;

namespace Aukaria.Application.Interfaces;

public interface IAnalisisJobService
{
    Task<(AnalisisJobResponseDto Job, bool EsNuevo)> EncolarAnalisisAsync(
        SolicitudAnalisisRequestDto solicitud,
        string nombreArchivo,
        Stream pdfStream,
        CancellationToken ct = default);

    Task<AnalisisJobResponseDto?> ObtenerEstadoAsync(
        Guid jobId,
        Guid empresaId,
        CancellationToken ct = default);
}
