namespace Aukaria.Domain.Entities;

public class UsuarioAnalisisAcceso
{
    public Guid Id { get; set; }
    public Guid UsuarioId { get; set; }
    public Guid EmpresaId { get; set; }
    public string MatriculaFMI { get; set; } = string.Empty;
    public Guid AnalisisPredialId { get; set; }
    public DateTime PrimerAccesoUtc { get; set; }
    public DateTime UltimoAccesoUtc { get; set; }
    public bool ActualizadoPorOtroUsuario { get; set; }
    public DateTime? FechaUltimaActualizacionUtc { get; set; }
}
