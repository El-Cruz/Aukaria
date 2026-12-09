using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aukaria.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AgregarAccesoGlobalYLimpiarDuplicadosFmi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UsuarioAnalisisAccesos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UsuarioId = table.Column<Guid>(type: "uuid", nullable: false),
                    EmpresaId = table.Column<Guid>(type: "uuid", nullable: false),
                    MatriculaFMI = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    AnalisisPredialId = table.Column<Guid>(type: "uuid", nullable: false),
                    PrimerAccesoUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UltimoAccesoUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ActualizadoPorOtroUsuario = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    FechaUltimaActualizacionUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UsuarioAnalisisAccesos", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_UsuarioAnalisisAccesos_MatriculaFMI",
                table: "UsuarioAnalisisAccesos",
                column: "MatriculaFMI");

            migrationBuilder.CreateIndex(
                name: "IX_UsuarioAnalisisAccesos_UsuarioId_AnalisisPredialId",
                table: "UsuarioAnalisisAccesos",
                columns: new[] { "UsuarioId", "AnalisisPredialId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UsuarioAnalisisAccesos_UsuarioId_MatriculaFMI",
                table: "UsuarioAnalisisAccesos",
                columns: new[] { "UsuarioId", "MatriculaFMI" },
                unique: true,
                filter: "\"MatriculaFMI\" <> ''");

            migrationBuilder.Sql("""
                UPDATE "AnalisisPrediales"
                SET "MatriculaFMI" = UPPER(TRIM(REGEXP_REPLACE(REGEXP_REPLACE("MatriculaFMI", '\s*[–—-]\s*', '-', 'g'), '\s+', '', 'g')))
                WHERE "MatriculaFMI" IS NOT NULL AND "MatriculaFMI" <> '';

                WITH ranked AS (
                    SELECT "Id",
                           "MatriculaFMI",
                           FIRST_VALUE("Id") OVER (
                               PARTITION BY "MatriculaFMI"
                               ORDER BY "FechaExpedicionCertificado" DESC NULLS LAST, "FechaAnalisis" DESC, "Id" DESC
                           ) AS winner_id,
                           ROW_NUMBER() OVER (
                               PARTITION BY "MatriculaFMI"
                               ORDER BY "FechaExpedicionCertificado" DESC NULLS LAST, "FechaAnalisis" DESC, "Id" DESC
                           ) AS rn
                    FROM "AnalisisPrediales"
                    WHERE "MatriculaFMI" <> ''
                )
                UPDATE "AnalisisPrediales" AS a
                SET "Reemplazado" = true,
                    "ReemplazadoPorId" = r.winner_id
                FROM ranked AS r
                WHERE a."Id" = r."Id"
                  AND r.rn > 1;

                WITH winners AS (
                    SELECT DISTINCT ON ("MatriculaFMI") "Id" AS winner_id
                    FROM "AnalisisPrediales"
                    WHERE "MatriculaFMI" <> ''
                    ORDER BY "MatriculaFMI", "FechaExpedicionCertificado" DESC NULLS LAST, "FechaAnalisis" DESC, "Id" DESC
                )
                UPDATE "AnalisisPrediales" AS a
                SET "Reemplazado" = false,
                    "ReemplazadoPorId" = NULL
                FROM winners AS w
                WHERE a."Id" = w.winner_id;

                WITH winners AS (
                    SELECT "Id" AS winner_id, "MatriculaFMI", "UsuarioId" AS winner_usuario_id, "FechaAnalisis" AS winner_fecha
                    FROM "AnalisisPrediales"
                    WHERE "Reemplazado" = false AND "MatriculaFMI" <> ''
                ),
                user_fmi AS (
                    SELECT DISTINCT ON (a."UsuarioId", a."MatriculaFMI")
                           a."UsuarioId",
                           a."EmpresaId",
                           a."MatriculaFMI",
                           a."FechaAnalisis" AS user_fecha,
                           w.winner_id,
                           w.winner_usuario_id,
                           w.winner_fecha
                    FROM "AnalisisPrediales" AS a
                    INNER JOIN winners AS w ON w."MatriculaFMI" = a."MatriculaFMI"
                    ORDER BY a."UsuarioId", a."MatriculaFMI", a."FechaAnalisis" DESC
                )
                INSERT INTO "UsuarioAnalisisAccesos" (
                    "Id", "UsuarioId", "EmpresaId", "MatriculaFMI", "AnalisisPredialId",
                    "PrimerAccesoUtc", "UltimoAccesoUtc", "ActualizadoPorOtroUsuario", "FechaUltimaActualizacionUtc"
                )
                SELECT
                    gen_random_uuid(),
                    uf."UsuarioId",
                    uf."EmpresaId",
                    uf."MatriculaFMI",
                    uf.winner_id,
                    uf.user_fecha,
                    GREATEST(uf.user_fecha, uf.winner_fecha),
                    (uf.winner_usuario_id <> uf."UsuarioId"),
                    CASE WHEN uf.winner_usuario_id <> uf."UsuarioId" THEN uf.winner_fecha ELSE NULL END
                FROM user_fmi AS uf
                ON CONFLICT DO NOTHING;

                INSERT INTO "UsuarioAnalisisAccesos" (
                    "Id", "UsuarioId", "EmpresaId", "MatriculaFMI", "AnalisisPredialId",
                    "PrimerAccesoUtc", "UltimoAccesoUtc", "ActualizadoPorOtroUsuario", "FechaUltimaActualizacionUtc"
                )
                SELECT
                    gen_random_uuid(),
                    a."UsuarioId",
                    a."EmpresaId",
                    '',
                    a."Id",
                    a."FechaAnalisis",
                    a."FechaAnalisis",
                    false,
                    NULL
                FROM "AnalisisPrediales" AS a
                WHERE a."Reemplazado" = false AND a."MatriculaFMI" = ''
                ON CONFLICT DO NOTHING;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_AnalisisPrediales_MatriculaFMI_Vigente",
                table: "AnalisisPrediales",
                column: "MatriculaFMI",
                unique: true,
                filter: "\"Reemplazado\" = false AND \"MatriculaFMI\" <> ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AnalisisPrediales_MatriculaFMI_Vigente",
                table: "AnalisisPrediales");

            migrationBuilder.DropTable(
                name: "UsuarioAnalisisAccesos");
        }
    }
}
