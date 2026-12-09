using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aukaria.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AgregarIndiceHistorialUsuario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_AnalisisPrediales_UsuarioId_Reemplazado_FechaAnalisis",
                table: "AnalisisPrediales",
                columns: new[] { "UsuarioId", "Reemplazado", "FechaAnalisis" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AnalisisPrediales_UsuarioId_Reemplazado_FechaAnalisis",
                table: "AnalisisPrediales");
        }
    }
}
