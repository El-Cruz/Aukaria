using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aukaria.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AgregarTablaAnalisisJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AnalisisJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmpresaId = table.Column<Guid>(type: "uuid", nullable: false),
                    UsuarioId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sha256Archivo = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NombreArchivo = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    MatriculaFMI = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    TipoDocumento = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false, defaultValue: "CTL"),
                    Proposito = table.Column<int>(type: "integer", nullable: false),
                    Idioma = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "es"),
                    Estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Pending"),
                    EtapaActual = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false, defaultValue: "EnCola"),
                    PorcentajeProgreso = table.Column<int>(type: "integer", nullable: false),
                    RutaArchivoTemporal = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    AnalisisPredialId = table.Column<Guid>(type: "uuid", nullable: true),
                    ErrorMensaje = table.Column<string>(type: "text", nullable: true),
                    Intentos = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalisisJobs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AnalisisJobs_EmpresaId_Sha256Archivo_Proposito_Idioma_Est~",
                table: "AnalisisJobs",
                columns: new[] { "EmpresaId", "Sha256Archivo", "Proposito", "Idioma", "Estado" });

            migrationBuilder.CreateIndex(
                name: "IX_AnalisisJobs_Estado_UpdatedAt",
                table: "AnalisisJobs",
                columns: new[] { "Estado", "UpdatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AnalisisJobs");
        }
    }
}
