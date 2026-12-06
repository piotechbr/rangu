using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;
using Rangu.Domain;

namespace Rangu.Infrastructure;

/// <summary>Usuário dos portais (restaurante, empresa, administração). Colaboradores não usam esta tabela.</summary>
public class Usuario : IdentityUser<Guid>
{
    public required string Nome { get; set; }
    public PerfilUsuario Perfil { get; set; }
    public Guid? EmpresaId { get; set; }
    public Guid? RestauranteId { get; set; }
}

public class RanguDbContext(DbContextOptions<RanguDbContext> options)
    : IdentityDbContext<Usuario, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    /// <summary>Chaves que protegem os cookies de login; no banco porque o disco do Render é apagado a cada publicação.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>Opções do Npgsql: o histórico de migrações continua no "public", onde sempre esteve.</summary>
    public static void OpcoesNpgsql(NpgsqlDbContextOptionsBuilder o) =>
        o.MigrationsHistoryTable("__EFMigrationsHistory", "public");

    public DbSet<Empresa> Empresas => Set<Empresa>();
    public DbSet<Filial> Filiais => Set<Filial>();
    public DbSet<Colaborador> Colaboradores => Set<Colaborador>();
    public DbSet<Restaurante> Restaurantes => Set<Restaurante>();
    public DbSet<Convenio> Convenios => Set<Convenio>();
    public DbSet<Consumo> Consumos => Set<Consumo>();
    public DbSet<Fechamento> Fechamentos => Set<Fechamento>();
    public DbSet<Prato> Pratos => Set<Prato>();
    public DbSet<PratoNaData> PratosNaData => Set<PratoNaData>();
    public DbSet<Imagem> Imagens => Set<Imagem>();
    public DbSet<Pedido> Pedidos => Set<Pedido>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        // Esquema próprio: o Supabase expõe o "public" pela API REST (chave anon); o "rangu" não.
        b.HasDefaultSchema("rangu");

        b.Entity<Empresa>(e =>
        {
            e.Property(x => x.Nome).HasMaxLength(200);
            e.Property(x => x.Cnpj).HasMaxLength(14);
            e.HasIndex(x => x.Cnpj).IsUnique();
            e.Property(x => x.Codigo).HasMaxLength(40);
            e.HasIndex(x => x.Codigo).IsUnique();
            // Um restaurante tem no máximo uma carteira de clientes.
            e.HasIndex(x => x.RestauranteProprioId).IsUnique().HasFilter("\"RestauranteProprioId\" IS NOT NULL");
            e.HasOne<Restaurante>().WithMany().HasForeignKey(x => x.RestauranteProprioId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ValorSubsidio).HasPrecision(10, 2);
            e.Property(x => x.ValorCobranca).HasPrecision(10, 2);
        });

        b.Entity<Filial>(e =>
        {
            e.Property(x => x.Nome).HasMaxLength(200);
            e.Property(x => x.Endereco).HasMaxLength(300);
            e.Property(x => x.Cidade).HasMaxLength(120);
            e.Property(x => x.Uf).HasMaxLength(2);
            e.HasOne(x => x.Empresa).WithMany(x => x.Filiais).HasForeignKey(x => x.EmpresaId);
        });

        b.Entity<Colaborador>(e =>
        {
            e.Property(x => x.Nome).HasMaxLength(200);
            e.Property(x => x.Matricula).HasMaxLength(50);
            e.Property(x => x.Cpf).HasMaxLength(11);
            e.Property(x => x.Usuario).HasMaxLength(100);
            e.Property(x => x.Setor).HasMaxLength(100);
            e.Property(x => x.CodigoAtivacao).HasMaxLength(8);
            e.HasIndex(x => new { x.EmpresaId, x.Matricula }).IsUnique();
            e.HasIndex(x => new { x.EmpresaId, x.Cpf }).IsUnique().HasFilter("\"Cpf\" IS NOT NULL");
            e.HasIndex(x => new { x.EmpresaId, x.Usuario }).IsUnique().HasFilter("\"Usuario\" IS NOT NULL");
            e.HasIndex(x => x.Matricula);
        });

        b.Entity<Restaurante>(e =>
        {
            e.Property(x => x.Nome).HasMaxLength(200);
            e.Property(x => x.Cnpj).HasMaxLength(14);
            e.HasIndex(x => x.Cnpj).IsUnique();
            e.Property(x => x.Cidade).HasMaxLength(120);
            e.Property(x => x.Uf).HasMaxLength(2);
            e.HasOne<Empresa>().WithMany().HasForeignKey(x => x.CriadoPorEmpresaId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Convenio>(e =>
        {
            e.HasIndex(x => new { x.EmpresaId, x.RestauranteId });
        });

        b.Entity<ConvenioFilial>(e =>
        {
            e.HasKey(x => new { x.ConvenioId, x.FilialId });
            e.HasOne<Convenio>().WithMany(x => x.Filiais).HasForeignKey(x => x.ConvenioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Filial).WithMany().HasForeignKey(x => x.FilialId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Consumo>(e =>
        {
            e.Property(x => x.ValorSubsidio).HasPrecision(10, 2);
            e.Property(x => x.ValorCobradoColaborador).HasPrecision(10, 2);
            e.Property(x => x.MotivoContestacao).HasMaxLength(500);
            // Um uso do subsídio por colaborador por dia (cancelados e refeições para terceiros não contam). Garantido pelo banco.
            e.HasIndex(x => new { x.ColaboradorId, x.Data }).IsUnique()
                .HasFilter($"\"Status\" <> {(int)StatusConsumo.Cancelado} AND \"ParaTerceiro\" IS NULL");
            e.Property(x => x.ParaTerceiro).HasMaxLength(Pedido.TamanhoTerceiro);
            e.HasIndex(x => new { x.EmpresaId, x.RestauranteId, x.Data });
            e.HasOne(x => x.Colaborador).WithMany().HasForeignKey(x => x.ColaboradorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Restaurante).WithMany().HasForeignKey(x => x.RestauranteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Fechamento>().WithMany(x => x.Consumos).HasForeignKey(x => x.FechamentoId);
        });

        b.Entity<Fechamento>(e =>
        {
            e.Property(x => x.Total).HasPrecision(12, 2);
            e.HasIndex(x => new { x.EmpresaId, x.RestauranteId, x.Competencia }).IsUnique();
        });

        b.Entity<Prato>(e =>
        {
            e.Property(x => x.Nome).HasMaxLength(120);
            e.Property(x => x.Descricao).HasMaxLength(500);
            e.Property(x => x.Preco).HasPrecision(10, 2);
            e.HasIndex(x => x.RestauranteId);
            e.HasOne(x => x.Restaurante).WithMany().HasForeignKey(x => x.RestauranteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Imagem>().WithMany().HasForeignKey(x => x.ImagemId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<PratoNaData>(e =>
        {
            e.HasKey(x => new { x.PratoId, x.Data });
            e.HasIndex(x => x.Data);
            e.HasOne<Prato>().WithMany().HasForeignKey(x => x.PratoId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Pedido>(e =>
        {
            e.Property(x => x.NomePrato).HasMaxLength(120);
            e.Property(x => x.Observacao).HasMaxLength(Pedido.TamanhoObservacao);
            e.Property(x => x.LocalEntrega).HasMaxLength(200);
            e.Property(x => x.Preco).HasPrecision(10, 2);
            e.Property(x => x.ValorAPagar).HasPrecision(10, 2);
            // Um pedido para si por colaborador por dia (cancelados e pedidos para terceiros não contam). Garantido pelo banco.
            e.HasIndex(x => new { x.ColaboradorId, x.Data }).IsUnique()
                .HasFilter($"\"Status\" <> {(int)StatusPedido.Cancelado} AND \"ParaTerceiro\" IS NULL");
            e.Property(x => x.ParaTerceiro).HasMaxLength(Pedido.TamanhoTerceiro);
            e.HasIndex(x => new { x.RestauranteId, x.Data });
            e.HasOne(x => x.Colaborador).WithMany().HasForeignKey(x => x.ColaboradorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Restaurante).WithMany().HasForeignKey(x => x.RestauranteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Empresa).WithMany().HasForeignKey(x => x.EmpresaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Prato>().WithMany().HasForeignKey(x => x.PratoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Consumo>().WithMany().HasForeignKey(x => x.ConsumoId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
