using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rangu.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AcessoColaborador : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Codigo",
                table: "Empresas",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "BloqueadoAte",
                table: "Colaboradores",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoAtivacao",
                table: "Colaboradores",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FalhasLogin",
                table: "Colaboradores",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_Empresas_Codigo",
                table: "Empresas",
                column: "Codigo",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Empresas_Codigo",
                table: "Empresas");

            migrationBuilder.DropColumn(
                name: "Codigo",
                table: "Empresas");

            migrationBuilder.DropColumn(
                name: "BloqueadoAte",
                table: "Colaboradores");

            migrationBuilder.DropColumn(
                name: "CodigoAtivacao",
                table: "Colaboradores");

            migrationBuilder.DropColumn(
                name: "FalhasLogin",
                table: "Colaboradores");
        }
    }
}
