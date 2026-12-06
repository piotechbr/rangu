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
        bool delivery = true, TimeOnly? limite = null, TimeOnly? cancelamentos = null, int? limiteDia = null, bool terceiros = false, bool especial = false)
    {
        await using var db = pg.NovoContexto();
        var s = Random.Shared.NextInt64(10_000_000_000_000, 99_999_999_999_999).ToString();
        var empresa = new Empresa { Nome = "Metalúrgica", Cnpj = s, Codigo = "p" + s, ValorSubsidio = 25m };
        var filial = new Filial { EmpresaId = empresa.Id, Nome = "Fábrica 2" };
        var r = new Restaurante
        {
            Nome = "Cantina", Cnpj = s, PedidosAte = limite ?? new TimeOnly(10, 30), CancelamentosAte = cancelamentos,
            EntregaAs = new TimeOnly(12, 0), LimitePedidosDia = limiteDia, AceitaTerceiros = terceiros, AceitaPedidoEspecial = especial,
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
        Assert.Empty(await s.DeHojeAsync(c.Id));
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
        Assert.False(Assert.Single(await Servico().DeHojeAsync(c.Id)).PodeCancelar);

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
        Assert.Contains("300", (await Servico().PedirAsync(c.Id, new PedidoNovo(barato.Id, new string('x', 301)))).Erro);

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
        Assert.Single(await Servico().DeHojeAsync(c.Id));
    }

    [Fact]
    public async Task Pede_para_terceiros_alem_do_proprio_e_a_empresa_paga_como_convidado()
    {
        var (c, r, barato, caro, _) = await CenarioAsync(terceiros: true);
        await using (var db = pg.NovoContexto())
        {
            var e = await db.Empresas.SingleAsync(x => x.Id == c.EmpresaId);
            (e.CobrancaColaborador, e.ValorCobranca) = (TipoCobrancaColaborador.ValorFixo, 5m);
            await db.SaveChangesAsync();
        }
        var s = Servico();

        // Primeiro para outra pessoa: não usa o benefício dele, que continua livre.
        var consultor = await s.PedirAsync(c.Id, new PedidoNovo(caro.Id, "sem sal", "  João   Souza – XYZ "));
        Assert.Null(consultor.Erro);
        Assert.Equal("João Souza – XYZ", consultor.Pedido!.ParaTerceiro);
        Assert.Null((await s.PedirAsync(c.Id, new PedidoNovo(barato.Id, null))).Erro);
        Assert.Null((await s.PedirAsync(c.Id, new PedidoNovo(barato.Id, null, "Maria (visitante)"))).Erro);
        Assert.Contains("já fez o pedido", (await s.PedirAsync(c.Id, new PedidoNovo(barato.Id, null))).Erro);

        var hoje = await s.DeHojeAsync(c.Id);
        Assert.Equal([null, "João Souza – XYZ", "Maria (visitante)"], hoje.Select(x => x.ParaTerceiro));

        await using var db2 = pg.NovoContexto();
        var consumos = await db2.Consumos.Where(x => x.ColaboradorId == c.Id).ToListAsync();
        Assert.Equal(3, consumos.Count);
        Assert.Equal(5m, consumos.Single(x => x.ParaTerceiro == null).ValorCobradoColaborador);
        Assert.All(consumos.Where(x => x.ParaTerceiro != null), x => Assert.Equal(0m, x.ValorCobradoColaborador));

        var lista = await s.DoRestauranteAsync(r.Id, Hoje);
        Assert.Equal(2, lista.Count(x => x.ParaTerceiro is not null));

        var fechamentos = new FechamentoService(db2, _relogio);
        var folha = Assert.Single(await fechamentos.ExportacaoFolhaAsync(c.EmpresaId, Hoje));
        Assert.Equal((1, 5m), (folha.Refeicoes, folha.ValorDescontar));
        var convidados = await fechamentos.TerceirosAsync(c.EmpresaId, Hoje);
        Assert.Equal(["João Souza – XYZ", "Maria (visitante)"], convidados.Select(x => x.ParaQuem));
        Assert.Equal("Ana", convidados[0].PedidoPor);
    }

    [Fact]
    public async Task Sem_permissao_do_restaurante_ou_sem_nome_nao_pede_para_terceiro()
    {
        var (c, _, barato, _, _) = await CenarioAsync();
        Assert.Contains("não aceita pedidos para outras pessoas", (await Servico().PedirAsync(c.Id, new PedidoNovo(barato.Id, null, "João"))).Erro);

        var (c2, _, barato2, _, _) = await CenarioAsync(terceiros: true);
        Assert.Contains("Informe o nome", (await Servico().PedirAsync(c2.Id, new PedidoNovo(barato2.Id, null, "   "))).Erro);
    }

    [Fact]
    public async Task Limite_de_pedidos_do_dia_do_restaurante()
    {
        var (c, r, barato, _, _) = await CenarioAsync(limiteDia: 2, terceiros: true);
        var s = Servico();
        Assert.Null((await s.PedirAsync(c.Id, new PedidoNovo(barato.Id, null))).Erro);
        var segundo = (await s.PedirAsync(c.Id, new PedidoNovo(barato.Id, null, "Consultor"))).Pedido!;
        Assert.Contains("todos os pedidos", (await s.PedirAsync(c.Id, new PedidoNovo(barato.Id, null, "Outro"))).Erro);

        var cardapio = new CardapioService(new FabricaDeTeste(pg));
        var visto = Assert.Single(await cardapio.ConveniadosAsync(c.Id, _relogio.GetUtcNow()), x => x.Id == r.Id);
        Assert.True(visto.LimiteAtingido);
        Assert.False(visto.AceitaPedidoAgora);

        // Cancelou um: abre vaga de novo.
        Assert.Null(await s.CancelarAsync(c.Id, segundo.Id));
        Assert.Null((await s.PedirAsync(c.Id, new PedidoNovo(barato.Id, null, "Outro"))).Erro);
    }

    [Fact]
    public async Task Pedido_especial_descrito_pelo_colaborador()
    {
        var (c, r, _, _, _) = await CenarioAsync();
        Assert.Contains("não aceita pedido especial", (await Servico().PedirAsync(c.Id, new PedidoNovo(null, "só carne", null, r.Id))).Erro);

        var (c2, r2, _, _, _) = await CenarioAsync(especial: true);
        Assert.Contains("Descreva", (await Servico().PedirAsync(c2.Id, new PedidoNovo(null, "  ", null, r2.Id))).Erro);
        var res = await Servico().PedirAsync(c2.Id, new PedidoNovo(null, "Só carne e salada, sem arroz", null, r2.Id));
        Assert.Null(res.Erro);
        Assert.Equal(Pedido.NomeEspecial, res.Pedido!.Prato);
        Assert.Equal(0, res.Pedido.ValorAPagar);

        var lista = await Servico().DoRestauranteAsync(r2.Id, Hoje);
        Assert.Equal(("Pedido especial", "Só carne e salada, sem arroz"), (lista[0].Prato, lista[0].Observacao));
        await using var db = pg.NovoContexto();
        Assert.Equal(25m, (await db.Consumos.SingleAsync(x => x.ColaboradorId == c2.Id)).ValorSubsidio);
    }

    [Fact]
    public async Task Depois_do_horario_de_entrega_o_pedido_fica_um_tempo_na_tela_e_depois_so_no_historico()
    {
        var (c, _, barato, _, _) = await CenarioAsync(); // entrega às 12:00
        Assert.Null((await Servico().PedirAsync(c.Id, new PedidoNovo(barato.Id, null))).Erro);

        _relogio.Agora = DateTimeOffset.Parse("2026-12-03T15:00:00Z"); // 12:00 em Brasília: ainda aparece
        Assert.Single(await Servico().DeHojeAsync(c.Id));
        _relogio.Agora = DateTimeOffset.Parse("2026-12-03T17:00:00Z"); // 14:00: ainda dá para avisar que não chegou
        Assert.Single(await Servico().DeHojeAsync(c.Id));
        _relogio.Agora = DateTimeOffset.Parse("2026-12-03T17:01:00Z"); // 14:01: só no histórico
        Assert.Empty(await Servico().DeHojeAsync(c.Id));

        await using var db = pg.NovoContexto();
        var historico = await new AcessoColaboradorService(db, _relogio).HistoricoAsync(c.Id, 2026, 12);
        Assert.Equal("Entrega · Marmita", Assert.Single(historico.Itens).Pedido);
    }

    [Fact]
    public async Task Avisa_que_nao_recebeu_so_depois_do_horario_de_entrega_e_o_restaurante_ve()
    {
        var (c, r, barato, _, _) = await CenarioAsync(); // entrega às 12:00
        var pedido = (await Servico().PedirAsync(c.Id, new PedidoNovo(barato.Id, null))).Pedido!;
        Assert.False(pedido.PodeAvisarNaoRecebido);
        Assert.NotNull(await Servico().AvisarNaoRecebidoAsync(c.Id, pedido.Id)); // 09:00: cedo demais

        _relogio.Agora = DateTimeOffset.Parse("2026-12-03T15:20:00Z"); // 12:20
        Assert.True(Assert.Single(await Servico().DeHojeAsync(c.Id)).PodeAvisarNaoRecebido);
        var outro = await CenarioAsync();
        Assert.NotNull(await Servico().AvisarNaoRecebidoAsync(outro.c.Id, pedido.Id)); // pedido de outra pessoa
        Assert.Null(await Servico().AvisarNaoRecebidoAsync(c.Id, pedido.Id));

        var naTela = Assert.Single(await Servico().DeHojeAsync(c.Id));
        Assert.False(naTela.PodeAvisarNaoRecebido);
        Assert.Equal(_relogio.Agora, naTela.NaoRecebidoEm);
        Assert.Equal(_relogio.Agora, Assert.Single(await Servico().DoRestauranteAsync(r.Id, Hoje)).NaoRecebidoEm);
    }

    [Theory]
    [InlineData(null, "(11) 98765-4321", "(11) 98765-4321")] // telefone celular serve de WhatsApp
    [InlineData(null, "(11) 3333-4444", null)]               // fixo não
    [InlineData("11 91234-5678", "(11) 3333-4444", "11 91234-5678")]
    public void Numero_do_whatsapp(string? whats, string? telefone, string? esperado) =>
        Assert.Equal(esperado, WhatsApp.Numero(whats, telefone));

    [Fact]
    public void Link_do_whatsapp_tem_o_codigo_do_brasil_e_a_mensagem()
    {
        Assert.Equal("https://wa.me/5511987654321", WhatsApp.Link("(11) 98765-4321"));
        Assert.Equal("https://wa.me/5511987654321?text=Ol%C3%A1%21", WhatsApp.Link("+55 11 98765-4321", "Olá!"));
    }
}
