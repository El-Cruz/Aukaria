using Aukaria.Domain.Enums;

namespace Aukaria.Application.DTOs.Responses;

public sealed class AnalisisHistorialItemDto
{
    public Guid Id { get; set; }
    public string MatriculaFMI { get; set; } = string.Empty;
    public string ORIP { get; set; } = string.Empty;
    public string NombrePredio { get; set; } = string.Empty;
    public PropositoAnalisis Proposito { get; set; }
    public TipoDocumentoJuridico TipoDocumento { get; set; }
    public EstadoViabilidad Viabilidad { get; set; }
    public DateTime FechaAnalisis { get; set; }
    public DateOnly? FechaExpedicionCertificado { get; set; }
    public string Idioma { get; set; } = "es";
    public bool ActualizadoPorOtroUsuario { get; set; }
    public DateTime? FechaUltimaActualizacionUtc { get; set; }
}
