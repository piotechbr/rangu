using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rangu.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AjustesDoDia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<TimeOnly>(
                name: "CancelamentosAte",
                schema: "rangu",
                table: "Restaurantes",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Incluido",
                schema: "rangu",
                table: "PratosNaData",
                type: "boolean",
                nullable: true);

            // Antes, a linha de um prato do dia (Disponibilidade = 3) já queria dizer "incluído naquela data".
            migrationBuilder.Sql("""
                UPDATE rangu."PratosNaData" m SET "Incluido" = true
                FROM rangu."Pratos" p
                WHERE p."Id" = m."PratoId" AND p."Disponibilidade" = 3;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CancelamentosAte",
                schema: "rangu",
                table: "Restaurantes");

            migrationBuilder.DropColumn(
                name: "Incluido",
                schema: "rangu",
                table: "PratosNaData");
        }
    }
}
