using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rangu.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Pedidos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<TimeOnly>(
                name: "EntregaAs",
                schema: "rangu",
                table: "Restaurantes",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "PedidosAte",
                schema: "rangu",
                table: "Restaurantes",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Pedidos",
                schema: "rangu",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmpresaId = table.Column<Guid>(type: "uuid", nullable: false),
                    RestauranteId = table.Column<Guid>(type: "uuid", nullable: false),
                    ColaboradorId = table.Column<Guid>(type: "uuid", nullable: false),
                    FilialId = table.Column<Guid>(type: "uuid", nullable: true),
                    PratoId = table.Column<Guid>(type: "uuid", nullable: false),
                    NomePrato = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Itens = table.Column<List<string>>(type: "text[]", nullable: false),
                    Preco = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    Observacao = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    LocalEntrega = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ValorAPagar = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Data = table.Column<DateOnly>(type: "date", nullable: false),
                    CriadoEm = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CanceladoEm = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConsumoId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Pedidos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Pedidos_Colaboradores_ColaboradorId",
                        column: x => x.ColaboradorId,
                        principalSchema: "rangu",
                        principalTable: "Colaboradores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Pedidos_Consumos_ConsumoId",
                        column: x => x.ConsumoId,
                        principalSchema: "rangu",
                        principalTable: "Consumos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Pedidos_Empresas_EmpresaId",
                        column: x => x.EmpresaId,
                        principalSchema: "rangu",
                        principalTable: "Empresas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Pedidos_Pratos_PratoId",
                        column: x => x.PratoId,
                        principalSchema: "rangu",
                        principalTable: "Pratos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Pedidos_Restaurantes_RestauranteId",
                        column: x => x.RestauranteId,
                        principalSchema: "rangu",
                        principalTable: "Restaurantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_ColaboradorId_Data",
                schema: "rangu",
                table: "Pedidos",
                columns: new[] { "ColaboradorId", "Data" },
                unique: true,
                filter: "\"Status\" <> 2");

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_ConsumoId",
                schema: "rangu",
                table: "Pedidos",
                column: "ConsumoId");

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_EmpresaId",
                schema: "rangu",
                table: "Pedidos",
                column: "EmpresaId");

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_PratoId",
                schema: "rangu",
                table: "Pedidos",
                column: "PratoId");

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_RestauranteId_Data",
                schema: "rangu",
                table: "Pedidos",
                columns: new[] { "RestauranteId", "Data" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Pedidos",
                schema: "rangu");

            migrationBuilder.DropColumn(
                name: "EntregaAs",
                schema: "rangu",
                table: "Restaurantes");

            migrationBuilder.DropColumn(
                name: "PedidosAte",
                schema: "rangu",
                table: "Restaurantes");
        }
    }
}
