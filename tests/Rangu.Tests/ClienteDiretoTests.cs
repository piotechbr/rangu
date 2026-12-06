using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Infrastructure;
using Rangu.Shared;

namespace Rangu.Tests;

/// <summary>Restaurante cliente direto: clientes próprios, só pedido pelo app, pagam na entrega, sem empresa no meio.</summary>
public class ClienteDiretoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    // 03/12/2026 às 09:00 em Brasília. Pedidos até 10:30.
    private readonly RelogioFixo _relogio = new(DateTimeOffset.Parse("2026-12-03T12:00:00Z"));
    private static readonly DateOnly Hoje = new(2026, 12, 3);

    private CarteiraService Carteiras() => new(new FabricaDeTeste(pg), _relogio);

    private PedidoService Pedidos()
    {
        var fabrica = new FabricaDeTeste(pg);
        return new PedidoService(fabrica, new CardapioService(fabrica), _relogio);
    }

    private async Task<(Restaurante r, Prato comPreco, Prato semPreco, Empresa carteira)> CenarioAsync()
    {
        var s = Random.Shared.NextInt64(10_000_000_000_000, 99_999_999_999_999).ToString();
        await using (var db = pg.NovoContexto())
        {
            var r = new Restaurante { Nome = $"Cantina da Ána {s}", Cnpj = s, PedidosAte = new TimeOnly(10, 30), EntregaAs = new TimeOnly(12, 0), Cidade = "Campinas" };
            db.Restaurantes.Add(r);
            db.Pratos.AddRange(
                new Prato { RestauranteId = r.Id, Nome = "Executivo", Preco = 24.90m },
                new Prato { RestauranteId = r.Id, Nome = "Prato do dia" });
            await db.SaveChangesAsync();
            Assert.Null(await Carteiras().AtivarAsync(r.Id));
        }
        await using var ctx = pg.NovoContexto();
        var rest = await ctx.Restaurantes.SingleAsync(x => x.Cnpj == s);
        var pratos = await ctx.Pratos.Where(p => p.RestauranteId == rest.Id).ToListAsync();
        var carteira = await ctx.Empresas.SingleAsync(e => e.RestauranteProprioId == rest.Id);
        return (rest, pratos.Single(p => p.Preco != null), pratos.Single(p => p.Preco == null), carteira);
    }

    [Fact]
    public async Task Ativar_cria_carteira_com_link_local_e_convenio_de_entrega()
    {
        var (r, _, _, carteira) = await CenarioAsync();
        Assert.StartsWith("cantina-da-ana-", carteira.Codigo);
        Assert.True(carteira.ClienteDireto);
        Assert.Equal(TipoLoginColaborador.Celular, carteira.TipoLogin);
        Assert.Equal(0m, carteira.ValorSubsidio);

        await using var db = pg.NovoContexto();
        var v = await db.Convenios.SingleAsync(c => c.EmpresaId == carteira.Id);
        Assert.True(v is { Delivery: true, Presencial: false, Ativo: true });
        Assert.Equal("Principal", Assert.Single(await Carteiras().LocaisAsync(r.Id)).Nome);

        // Ativar de novo não duplica nada.
        Assert.Null(await Carteiras().AtivarAsync(r.Id));
        Assert.Equal(1, await db.Empresas.CountAsync(e => e.RestauranteProprioId == r.Id));
    }

    [Fact]
    public async Task Restaurante_cadastra_cliente_que_cria_a_senha_e_entra_pelo_celular()
    {
        var (r, _, _, carteira) = await CenarioAsync();
        var local = (await Carteiras().LocaisAsync(r.Id)).Single();
        var (erro, codigo) = await Carteiras().NovoClienteAsync(r.Id, "  Bruno   Souza ", "(19) 99876-5432", local.Id);
        Assert.Null(erro);
        Assert.NotNull(codigo);
        Assert.Equal("Já existe um cliente com este celular.", (await Carteiras().NovoClienteAsync(r.Id, "Outro", "19998765432", local.Id)).Erro);

        await using (var db = pg.NovoContexto())
        {
            var acesso = new AcessoColaboradorService(db, _relogio);
            Assert.Null((await acesso.AtivarAsync(new PedidoAtivar(carteira.Codigo, "+55 19 99876-5432", codigo!, "senha-forte-1"))).Erro);
        }
        await using (var db = pg.NovoContexto())
        {
            var entrou = await new AcessoColaboradorService(db, _relogio).EntrarAsync(new PedidoEntrar(carteira.Codigo, "19 998765432", "senha-forte-1"));
            Assert.Null(entrou.Erro);
            var perfil = await new AcessoColaboradorService(db, _relogio).PerfilAsync(entrou.Colaborador!.Id);
            Assert.True(perfil!.ClienteDireto);
            Assert.Equal("Principal", perfil.LocalEntrega);
        }

        // Bloqueado não entra.
        var cliente = (await Carteiras().ClientesAsync(r.Id)).Single();
        Assert.Equal("Bruno Souza", cliente.Nome);
        Assert.True(await Carteiras().AlternarBloqueioAsync(r.Id, cliente.Id));
        await using (var db = pg.NovoContexto())
            Assert.NotNull((await new AcessoColaboradorService(db, _relogio).EntrarAsync(new PedidoEntrar(carteira.Codigo, "19998765432", "senha-forte-1"))).Erro);
    }

    [Fact]
    public async Task Cliente_se_cadastra_pelo_link_pede_e_paga_na_entrega()
    {
        var (r, comPreco, semPreco, carteira) = await CenarioAsync();
        Assert.Null(await Carteiras().SalvarLocalAsync(r.Id, null, "Edifício Central", "Av. Brasil, 100"));
        var local = (await Carteiras().LocaisAsync(r.Id)).Single(l => l.Nome == "Edifício Central");

        Guid clienteId;
        await using (var db = pg.NovoContexto())
        {
            var acesso = new AcessoColaboradorService(db, _relogio);
            var res = await acesso.CadastrarAsync(new PedidoCadastro(carteira.Codigo, "Carla Dias", "(19) 91234-5678", local.Id, "senha-forte-1"));
            Assert.Null(res.Erro);
            clienteId = res.Colaborador!.Id;
            Assert.Contains("já tem cadastro",
                (await acesso.CadastrarAsync(new PedidoCadastro(carteira.Codigo, "Carla", "19912345678", local.Id, "senha-forte-1"))).Erro);
        }

        var pedido = await Pedidos().PedirAsync(clienteId, new PedidoNovo(comPreco.Id, null));
        Assert.Null(pedido.Erro);
        Assert.Equal(24.90m, pedido.Pedido!.ValorAPagar);
        Assert.Equal("Edifício Central", pedido.Pedido.Local);

        var lista = await Pedidos().DoRestauranteAsync(r.Id, Hoje);
        var doRestaurante = Assert.Single(lista);
        Assert.Equal(PedidoService.NomeClientesDiretos, doRestaurante.Empresa);
        Assert.Null(doRestaurante.PagoEm);

        Assert.True(await Pedidos().MarcarPagoAsync(r.Id, doRestaurante.Id, true));
        Assert.NotNull(Assert.Single(await Pedidos().DoRestauranteAsync(r.Id, Hoje)).PagoEm);
        Assert.True(await Pedidos().MarcarPagoAsync(r.Id, doRestaurante.Id, false));
        Assert.Null(Assert.Single(await Pedidos().DoRestauranteAsync(r.Id, Hoje)).PagoEm);
        Assert.False(await Pedidos().MarcarPagoAsync(Guid.NewGuid(), doRestaurante.Id, true));

        // Nada a acertar com empresa: a carteira não aparece nos pagamentos do mês.
        await using (var db = pg.NovoContexto())
        {
            var acertos = await new FechamentoService(db, _relogio).AcertosAsync(new DateOnly(2026, 12, 1), restauranteId: r.Id);
            Assert.Empty(acertos);
        }
        _ = semPreco;
    }

    [Fact]
    public async Task Desativar_tira_o_acesso_e_um_local_fica_sempre_ativo()
    {
        var (r, _, _, carteira) = await CenarioAsync();
        var principal = (await Carteiras().LocaisAsync(r.Id)).Single();
        Assert.NotNull(await Carteiras().AlternarLocalAsync(r.Id, principal.Id));

        await Carteiras().DesativarAsync(r.Id);
        await using var db = pg.NovoContexto();
        Assert.Null(await new AcessoColaboradorService(db, _relogio).EmpresaPorCodigoAsync(carteira.Codigo));
        Assert.False((await db.Convenios.SingleAsync(c => c.EmpresaId == carteira.Id)).Ativo);
    }
}
