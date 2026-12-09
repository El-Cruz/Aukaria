using Aukaria.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aukaria.Infrastructure.Persistence.Configurations;

public class UsuarioAnalisisAccesoConfiguration : IEntityTypeConfiguration<UsuarioAnalisisAcceso>
{
    public void Configure(EntityTypeBuilder<UsuarioAnalisisAcceso> builder)
    {
        builder.ToTable("UsuarioAnalisisAccesos");
        builder.HasKey(u => u.Id);

        builder.Property(u => u.MatriculaFMI).HasMaxLength(50).IsRequired();
        builder.Property(u => u.ActualizadoPorOtroUsuario).HasDefaultValue(false);

        builder.HasIndex(u => u.MatriculaFMI);
        builder.HasIndex(u => new { u.UsuarioId, u.AnalisisPredialId }).IsUnique();
        builder.HasIndex(u => new { u.UsuarioId, u.MatriculaFMI })
            .IsUnique()
            .HasFilter("\"MatriculaFMI\" <> ''");
    }
}
