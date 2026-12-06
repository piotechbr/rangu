using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rangu.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PagamentoDoFechamento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Comprovante",
                schema: "rangu",
                table: "Fechamentos",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DataPagamento",
                schema: "rangu",
                table: "Fechamentos",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Comprovante",
                schema: "rangu",
                table: "Fechamentos");

            migrationBuilder.DropColumn(
                name: "DataPagamento",
                schema: "rangu",
                table: "Fechamentos");
        }
    }
}
