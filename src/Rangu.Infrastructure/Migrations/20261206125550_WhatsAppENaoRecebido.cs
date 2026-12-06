using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rangu.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WhatsAppENaoRecebido : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "WhatsApp",
                schema: "rangu",
                table: "Restaurantes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NaoRecebidoEm",
                schema: "rangu",
                table: "Pedidos",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WhatsApp",
                schema: "rangu",
                table: "Restaurantes");

            migrationBuilder.DropColumn(
                name: "NaoRecebidoEm",
                schema: "rangu",
                table: "Pedidos");
        }
    }
}
