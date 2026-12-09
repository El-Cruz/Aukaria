using Aukaria.Domain.Enums;

namespace Aukaria.Application.DTOs.Responses;

public sealed class AnalisisJobResponseDto
{
    public Guid JobId { get; set; }
    public EstadoAnalisisJob Estado { get; set; }
    public string EtapaActual { get; set; } = string.Empty;
    public int PorcentajeProgreso { get; set; }
    public Guid? AnalisisPredialId { get; set; }
    public string? ErrorMensaje { get; set; }
    public bool EsDuplicado { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
