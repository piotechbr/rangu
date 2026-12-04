using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rangu.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PedidosParaTerceiros : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Pedidos_ColaboradorId_Data",
                schema: "rangu",
                table: "Pedidos");

            migrationBuilder.DropIndex(
                name: "IX_Consumos_ColaboradorId_Data",
                schema: "rangu",
                table: "Consumos");

            migrationBuilder.AddColumn<bool>(
                name: "AceitaTerceiros",
                schema: "rangu",
                table: "Restaurantes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LimitePedidosDia",
                schema: "rangu",
                table: "Restaurantes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ParaTerceiro",
                schema: "rangu",
                table: "Pedidos",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ParaTerceiro",
                schema: "rangu",
                table: "Consumos",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_ColaboradorId_Data",
                schema: "rangu",
                table: "Pedidos",
                columns: new[] { "ColaboradorId", "Data" },
                unique: true,
                filter: "\"Status\" <> 2 AND \"ParaTerceiro\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Consumos_ColaboradorId_Data",
                schema: "rangu",
                table: "Consumos",
                columns: new[] { "ColaboradorId", "Data" },
                unique: true,
                filter: "\"Status\" <> 3 AND \"ParaTerceiro\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Pedidos_ColaboradorId_Data",
                schema: "rangu",
                table: "Pedidos");

            migrationBuilder.DropIndex(
                name: "IX_Consumos_ColaboradorId_Data",
                schema: "rangu",
                table: "Consumos");

            migrationBuilder.DropColumn(
                name: "AceitaTerceiros",
                schema: "rangu",
                table: "Restaurantes");

            migrationBuilder.DropColumn(
                name: "LimitePedidosDia",
                schema: "rangu",
                table: "Restaurantes");

            migrationBuilder.DropColumn(
                name: "ParaTerceiro",
                schema: "rangu",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "ParaTerceiro",
                schema: "rangu",
                table: "Consumos");

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_ColaboradorId_Data",
                schema: "rangu",
                table: "Pedidos",
                columns: new[] { "ColaboradorId", "Data" },
                unique: true,
                filter: "\"Status\" <> 2");

            migrationBuilder.CreateIndex(
                name: "IX_Consumos_ColaboradorId_Data",
                schema: "rangu",
                table: "Consumos",
                columns: new[] { "ColaboradorId", "Data" },
                unique: true,
                filter: "\"Status\" <> 3");
        }
    }
}
