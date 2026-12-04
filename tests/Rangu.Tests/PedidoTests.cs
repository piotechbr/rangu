using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Infrastructure;
using Rangu.Shared;

namespace Rangu.Tests;

public class PedidoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    // 03/12/2026 às 09:00 em Brasília (12:00 UTC). Limite dos pedidos: 10:30.
    private readonly RelogioFixo _relogio = new(DateTimeOffset.Parse("2026-12-03T12:00:00Z"));
    private static readonly DateOnly Hoje = new(2026, 12, 3);

    private PedidoService Servico()
    {
        var fabrica = new FabricaDeTeste(pg);
        return new PedidoService(fabrica, new CardapioService(fabrica), _relogio);
    }

    private async Task<(Colaborador c, Restaurante r, Prato barato, Prato caro, Prato esgotado)> CenarioAsync(
        bool delivery = true, TimeOnly? limite = null, TimeOnly? cancelamentos = null)
    {
        await using var db = pg.NovoContexto();
        var s = Random.Shared.NextInt64(10_000_000_000_000, 99_999_999_999_999).ToString();
        var empresa = new Empresa { Nome = "Metalúrgica", Cnpj = s, Codigo = "p" + s, ValorSubsidio = 25m };
        var filial = new Filial { EmpresaId = empresa.Id, Nome = "Fábrica 2" };
        var r = new Restaurante
        {
            Nome = "Cantina", Cnpj = s, PedidosAte = limite ?? new TimeOnly(10, 30), CancelamentosAte = cancelamentos,
            EntregaAs = new TimeOnly(12, 0),
        };
        var c = new Colaborador { EmpresaId = empresa.Id, FilialId = filial.Id, Nome = "Ana", Matricula = "1" };
        var barato = new Prato { RestauranteId = r.Id, Nome = "Marmita", Itens = ["Arroz", "Feijão"] };
        var caro = new Prato { RestauranteId = r.Id, Nome = "Picanha", Preco = 32.50m };
        var esgotado = new Prato { RestauranteId = r.Id, Nome = "Peixe" };
        db.AddRange(empresa, filial, r, c, barato, caro, esgotado);
        db.Convenios.Add(new Convenio { EmpresaId = empresa.Id, RestauranteId = r.Id, Inicio = new DateOnly(2026, 1, 1), Delivery = delivery });
        db.PratosNaData.Add(new PratoNaData { PratoId = esgotado.Id, Data = Hoje, Esgotado = true });
        await db.SaveChangesAsync();
        return (c, r, barato, caro, esgotado);
    }

    [Fact]
    public async Task Pede_usa_o_beneficio_e_guarda_observacao_e_local()
    {
        var (c, r, barato, _, _) = await CenarioAsync();
        var res = await Servico().PedirAsync(c.Id, new PedidoNovo(barato.Id, "  sem cebola  "));

        Assert.Null(res.Erro);
        Assert.Equal("sem cebola", res.Pedido!.Observacao);
        Assert.Equal("Metalúrgica – Fábrica 2", res.Pedido.Local);
        Assert.Equal(0, res.Pedido.ValorAPagar);
        Assert.True(res.Pedido.PodeCancelar);

        await using var db = pg.NovoContexto();
        var consumo = await db.Consumos.SingleAsync(x => x.ColaboradorId == c.Id);
        Assert.Equal(OrigemConsumo.Pedido, consumo.Origem);
        Assert.Equal(25m, consumo.ValorSubsidio);
        var lista = await Servico().DoRestauranteAsync(r.Id, Hoje);
        Assert.Equal("sem cebola", Assert.Single(lista).Observacao);
    }

    [Fact]
    public async Task Prato_acima_do_beneficio_mostra_a_diferenca()
    {
        var (c, _, _, caro, _) = await CenarioAsync();
        var res = await Servico().PedirAsync(c.Id, new PedidoNovo(caro.Id, null));
        Assert.Equal(7.50m, res.Pedido!.ValorAPagar);
    }

    [Fact]
    public async Task So_um_pedido_por_dia_e_bloqueia_o_qr()
    {
        var (c, r, barato, caro, _) = await CenarioAsync();
        Assert.Null((await Servico().PedirAsync(c.Id, new PedidoNovo(barato.Id, null))).Erro);
        var segundo = await Servico().PedirAsync(c.Id, new PedidoNovo(caro.Id, null));
        Assert.Contains("já fez o pedido", segundo.Erro);

        await using var db = pg.NovoContexto();
        var qr = await new ConsumoService(db, _relogio).RegistrarPorQrAsync(r.Id, Guid.NewGuid(),
            CodigoTemporario.ConteudoQr(c.Id, CodigoTemporario.Gerar(c.SegredoCodigo, _relogio.Agora)));
        Assert.Equal(ErroConsumo.JaUsouHoje, qr.Erro);
    }

    [Fact]
    public async Task Cancela_ate_o_limite_e_pode_pedir_de_novo()
    {
        var (c, _, barato, caro, _) = await CenarioAsync();
        var s = Servico();
        var p = (await s.PedirAsync(c.Id, new PedidoNovo(barato.Id, null))).Pedido!;

        Assert.Null(await s.CancelarAsync(c.Id, p.Id));
        Assert.Null(await s.DeHojeAsync(c.Id));
        await using (var db = pg.NovoContexto())
            Assert.Equal(StatusConsumo.Cancelado, (await db.Consumos.SingleAsync(x => x.ColaboradorId == c.Id)).Status);

        Assert.Null((await s.PedirAsync(c.Id, new PedidoNovo(caro.Id, null))).Erro);
    }

    [Fact]
    public async Task Depois_do_limite_nao_pede_nem_cancela()
    {
        var (c, _, barato, caro, _) = await CenarioAsync();
        var p = (await Servico().PedirAsync(c.Id, new PedidoNovo(barato.Id, null))).Pedido!;

        _relogio.Agora = DateTimeOffset.Parse("2026-12-03T13:31:00Z"); // 10:31 em Brasília
        Assert.Contains("limite", await Servico().CancelarAsync(c.Id, p.Id));
        Assert.False((await Servico().DeHojeAsync(c.Id))!.PodeCancelar);

        var (outro, _, barato2, _, _) = await CenarioAsync();
        Assert.Contains("encerraram", (await Servico().PedirAsync(outro.Id, new PedidoNovo(barato2.Id, null))).Erro);
    }

    [Fact]
    public async Task Limite_de_cancelamento_e_separado_do_limite_de_pedido()
    {
        // Pedidos até 10:30, cancelamentos só até 09:30.
        var (c, _, barato, _, _) = await CenarioAsync(cancelamentos: new TimeOnly(9, 30));
        var p = (await Servico().PedirAsync(c.Id, new PedidoNovo(barato.Id, null))).Pedido!;
        Assert.Equal("09:30", p.CancelarAte);
        Assert.True(p.PodeCancelar);

        _relogio.Agora = DateTimeOffset.Parse("2026-12-03T12:45:00Z"); // 09:45: ainda pede, não cancela
        Assert.Contains("09:30", await Servico().CancelarAsync(c.Id, p.Id));
        var (outro, _, barato2, _, _) = await CenarioAsync(cancelamentos: new TimeOnly(9, 30));
        Assert.Null((await Servico().PedirAsync(outro.Id, new PedidoNovo(barato2.Id, null))).Erro);
    }

    [Fact]
    public async Task Recusa_esgotado_sem_entrega_e_observacao_longa()
    {
        var (c, _, barato, _, esgotado) = await CenarioAsync();
        Assert.Contains("esgotou", (await Servico().PedirAsync(c.Id, new PedidoNovo(esgotado.Id, null))).Erro);
        Assert.Contains("200", (await Servico().PedirAsync(c.Id, new PedidoNovo(barato.Id, new string('x', 201)))).Erro);

        var (semEntrega, _, prato, _, _) = await CenarioAsync(delivery: false);
        Assert.Contains("não faz entrega", (await Servico().PedirAsync(semEntrega.Id, new PedidoNovo(prato.Id, null))).Erro);
    }

    [Fact]
    public async Task Colaborador_nao_cancela_pedido_de_outro()
    {
        var (c, _, barato, _, _) = await CenarioAsync();
        var (outro, _, _, _, _) = await CenarioAsync();
        var p = (await Servico().PedirAsync(c.Id, new PedidoNovo(barato.Id, null))).Pedido!;
        Assert.NotNull(await Servico().CancelarAsync(outro.Id, p.Id));
        Assert.NotNull(await Servico().DeHojeAsync(c.Id));
    }
}
