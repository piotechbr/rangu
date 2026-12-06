using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rangu.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RestauranteClienteDireto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PagoEm",
                schema: "rangu",
                table: "Pedidos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RestauranteProprioId",
                schema: "rangu",
                table: "Empresas",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Empresas_RestauranteProprioId",
                schema: "rangu",
                table: "Empresas",
                column: "RestauranteProprioId",
                unique: true,
                filter: "\"RestauranteProprioId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Empresas_Restaurantes_RestauranteProprioId",
                schema: "rangu",
                table: "Empresas",
                column: "RestauranteProprioId",
                principalSchema: "rangu",
                principalTable: "Restaurantes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Empresas_Restaurantes_RestauranteProprioId",
                schema: "rangu",
                table: "Empresas");

            migrationBuilder.DropIndex(
                name: "IX_Empresas_RestauranteProprioId",
                schema: "rangu",
                table: "Empresas");

            migrationBuilder.DropColumn(
                name: "PagoEm",
                schema: "rangu",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "RestauranteProprioId",
                schema: "rangu",
                table: "Empresas");
        }
    }
}
