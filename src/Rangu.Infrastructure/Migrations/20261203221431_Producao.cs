using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Rangu.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Producao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "rangu");

            migrationBuilder.RenameTable(
                name: "Restaurantes",
                newName: "Restaurantes",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "Filiais",
                newName: "Filiais",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "Fechamentos",
                newName: "Fechamentos",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "Empresas",
                newName: "Empresas",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "Convenios",
                newName: "Convenios",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "Consumos",
                newName: "Consumos",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "Colaboradores",
                newName: "Colaboradores",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "AspNetUserTokens",
                newName: "AspNetUserTokens",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "AspNetUsers",
                newName: "AspNetUsers",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "AspNetUserRoles",
                newName: "AspNetUserRoles",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "AspNetUserLogins",
                newName: "AspNetUserLogins",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "AspNetUserClaims",
                newName: "AspNetUserClaims",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "AspNetRoles",
                newName: "AspNetRoles",
                newSchema: "rangu");

            migrationBuilder.RenameTable(
                name: "AspNetRoleClaims",
                newName: "AspNetRoleClaims",
                newSchema: "rangu");

            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                schema: "rangu",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FriendlyName = table.Column<string>(type: "text", nullable: true),
                    Xml = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                });

            // No Supabase, a tabela de migrações fica no "public": tira o acesso da API REST.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'anon') THEN
                    REVOKE ALL ON public."__EFMigrationsHistory" FROM anon, authenticated;
                  END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DataProtectionKeys",
                schema: "rangu");

            migrationBuilder.RenameTable(
                name: "Restaurantes",
                schema: "rangu",
                newName: "Restaurantes");

            migrationBuilder.RenameTable(
                name: "Filiais",
                schema: "rangu",
                newName: "Filiais");

            migrationBuilder.RenameTable(
                name: "Fechamentos",
                schema: "rangu",
                newName: "Fechamentos");

            migrationBuilder.RenameTable(
                name: "Empresas",
                schema: "rangu",
                newName: "Empresas");

            migrationBuilder.RenameTable(
                name: "Convenios",
                schema: "rangu",
                newName: "Convenios");

            migrationBuilder.RenameTable(
                name: "Consumos",
                schema: "rangu",
                newName: "Consumos");

            migrationBuilder.RenameTable(
                name: "Colaboradores",
                schema: "rangu",
                newName: "Colaboradores");

            migrationBuilder.RenameTable(
                name: "AspNetUserTokens",
                schema: "rangu",
                newName: "AspNetUserTokens");

            migrationBuilder.RenameTable(
                name: "AspNetUsers",
                schema: "rangu",
                newName: "AspNetUsers");

            migrationBuilder.RenameTable(
                name: "AspNetUserRoles",
                schema: "rangu",
                newName: "AspNetUserRoles");

            migrationBuilder.RenameTable(
                name: "AspNetUserLogins",
                schema: "rangu",
                newName: "AspNetUserLogins");

            migrationBuilder.RenameTable(
                name: "AspNetUserClaims",
                schema: "rangu",
                newName: "AspNetUserClaims");

            migrationBuilder.RenameTable(
                name: "AspNetRoles",
                schema: "rangu",
                newName: "AspNetRoles");

            migrationBuilder.RenameTable(
                name: "AspNetRoleClaims",
                schema: "rangu",
                newName: "AspNetRoleClaims");
        }
    }
}
