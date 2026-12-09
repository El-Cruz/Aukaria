using Aukaria.Domain.Entities;
using Aukaria.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aukaria.Infrastructure.Persistence.Configurations;

public class AnalisisJobConfiguration : IEntityTypeConfiguration<AnalisisJob>
{
    public void Configure(EntityTypeBuilder<AnalisisJob> builder)
    {
        builder.ToTable("AnalisisJobs");
        builder.HasKey(j => j.Id);

        builder.Property(j => j.Sha256Archivo).HasMaxLength(64).IsRequired();
        builder.Property(j => j.NombreArchivo).HasMaxLength(260).IsRequired();
        builder.Property(j => j.MatriculaFMI).HasMaxLength(50);
        builder.Property(j => j.Idioma).HasMaxLength(10).HasDefaultValue("es");
        builder.Property(j => j.EtapaActual).HasMaxLength(80).HasDefaultValue("EnCola");
        builder.Property(j => j.RutaArchivoTemporal).HasMaxLength(500);
        builder.Property(j => j.ErrorMensaje).HasColumnType("text");

        builder.Property(j => j.TipoDocumento)
            .HasConversion<string>()
            .HasMaxLength(40)
            .HasDefaultValue(TipoDocumentoJuridico.CTL)
            .HasSentinel(TipoDocumentoJuridico.CTL);

        builder.Property(j => j.Estado)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(EstadoAnalisisJob.Pending)
            .HasSentinel(EstadoAnalisisJob.Pending);

        builder.HasIndex(j => new { j.EmpresaId, j.Sha256Archivo, j.Proposito, j.Idioma, j.Estado });
        builder.HasIndex(j => new { j.Estado, j.UpdatedAt });
    }
}
