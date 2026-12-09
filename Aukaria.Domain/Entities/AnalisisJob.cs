using Aukaria.Domain.Enums;

namespace Aukaria.Domain.Entities;

public class AnalisisJob
{
    public Guid Id { get; set; }
    public Guid EmpresaId { get; set; }
    public Guid UsuarioId { get; set; }
    public string Sha256Archivo { get; set; } = string.Empty;
    public string NombreArchivo { get; set; } = string.Empty;
    public string MatriculaFMI { get; set; } = string.Empty;
    public TipoDocumentoJuridico TipoDocumento { get; set; } = TipoDocumentoJuridico.CTL;
    public PropositoAnalisis Proposito { get; set; }
    public string Idioma { get; set; } = "es";
    public EstadoAnalisisJob Estado { get; set; } = EstadoAnalisisJob.Pending;
    public string EtapaActual { get; set; } = "EnCola";
    public int PorcentajeProgreso { get; set; }
    public string? RutaArchivoTemporal { get; set; }
    public Guid? AnalisisPredialId { get; set; }
    public string? ErrorMensaje { get; set; }
    public int Intentos { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
