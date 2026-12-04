using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rangu.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FiliaisERestaurantes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Cidade",
                schema: "rangu",
                table: "Restaurantes",
                type: "character varying(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "CriadoPorEmpresaId",
                schema: "rangu",
                table: "Restaurantes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Uf",
                schema: "rangu",
                table: "Restaurantes",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Endereco",
                schema: "rangu",
                table: "Filiais",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Cidade",
                schema: "rangu",
                table: "Filiais",
                type: "character varying(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Uf",
                schema: "rangu",
                table: "Filiais",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ConvenioFilial",
                schema: "rangu",
                columns: table => new
                {
                    ConvenioId = table.Column<Guid>(type: "uuid", nullable: false),
                    FilialId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConvenioFilial", x => new { x.ConvenioId, x.FilialId });
                    table.ForeignKey(
                        name: "FK_ConvenioFilial_Convenios_ConvenioId",
                        column: x => x.ConvenioId,
                        principalSchema: "rangu",
                        principalTable: "Convenios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ConvenioFilial_Filiais_FilialId",
                        column: x => x.FilialId,
                        principalSchema: "rangu",
                        principalTable: "Filiais",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Restaurantes_CriadoPorEmpresaId",
                schema: "rangu",
                table: "Restaurantes",
                column: "CriadoPorEmpresaId");

            migrationBuilder.CreateIndex(
                name: "IX_ConvenioFilial_FilialId",
                schema: "rangu",
                table: "ConvenioFilial",
                column: "FilialId");

            migrationBuilder.AddForeignKey(
                name: "FK_Restaurantes_Empresas_CriadoPorEmpresaId",
                schema: "rangu",
                table: "Restaurantes",
                column: "CriadoPorEmpresaId",
                principalSchema: "rangu",
                principalTable: "Empresas",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // A filial passa a ser obrigatória: empresas com colaboradores sem filial ganham uma "Matriz"
            // (ou usam a filial ativa que já têm), e esses colaboradores vão para ela.
            migrationBuilder.Sql("""
                INSERT INTO rangu."Filiais" ("Id", "EmpresaId", "Nome", "Cidade", "Ativa")
                SELECT gen_random_uuid(), e."Id", 'Matriz', '', true
                FROM rangu."Empresas" e
                WHERE EXISTS (SELECT 1 FROM rangu."Colaboradores" c WHERE c."EmpresaId" = e."Id" AND c."FilialId" IS NULL)
                  AND NOT EXISTS (SELECT 1 FROM rangu."Filiais" f WHERE f."EmpresaId" = e."Id" AND f."Ativa");

                UPDATE rangu."Colaboradores" c
                SET "FilialId" = (SELECT f."Id" FROM rangu."Filiais" f WHERE f."EmpresaId" = c."EmpresaId" AND f."Ativa" ORDER BY f."Nome" LIMIT 1)
                WHERE c."FilialId" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Restaurantes_Empresas_CriadoPorEmpresaId",
                schema: "rangu",
                table: "Restaurantes");

            migrationBuilder.DropTable(
                name: "ConvenioFilial",
                schema: "rangu");

            migrationBuilder.DropIndex(
                name: "IX_Restaurantes_CriadoPorEmpresaId",
                schema: "rangu",
                table: "Restaurantes");

            migrationBuilder.DropColumn(
                name: "Cidade",
                schema: "rangu",
                table: "Restaurantes");

            migrationBuilder.DropColumn(
                name: "CriadoPorEmpresaId",
                schema: "rangu",
                table: "Restaurantes");

            migrationBuilder.DropColumn(
                name: "Uf",
                schema: "rangu",
                table: "Restaurantes");

            migrationBuilder.DropColumn(
                name: "Cidade",
                schema: "rangu",
                table: "Filiais");

            migrationBuilder.DropColumn(
                name: "Uf",
                schema: "rangu",
                table: "Filiais");

            migrationBuilder.AlterColumn<string>(
                name: "Endereco",
                schema: "rangu",
                table: "Filiais",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true);
        }
    }
}
