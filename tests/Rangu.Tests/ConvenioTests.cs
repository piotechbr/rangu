using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Infrastructure;
using Rangu.Shared;

namespace Rangu.Tests;

public class ConvenioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Inicio = new(2026, 1, 1);
    // 03/12/2026 às 09:00 em Brasília: antes do limite de pedidos (10:30).
    private readonly RelogioFixo _relogio = new(DateTimeOffset.Parse("2026-12-03T12:00:00Z"));

    private ConvenioService Servico => new(new FabricaDeTeste(pg));

    private static string NovoCnpj() => Random.Shared.NextInt64(10_000_000_000_000, 99_999_999_999_999).ToString();

    private async Task<(Empresa e, Filial sp, Filial rio)> EmpresaAsync()
    {
        await using var db = pg.NovoContexto();
        var s = NovoCnpj();
        var e = new Empresa { Nome = "Piotech", Cnpj = s, Codigo = "c" + s, ValorSubsidio = 25m };
        var sp = new Filial { EmpresaId = e.Id, Nome = "Matriz", Cidade = "São Paulo", Uf = "SP" };
        var rio = new Filial { EmpresaId = e.Id, Nome = "Rio", Cidade = "Rio de Janeiro", Uf = "RJ" };
        db.AddRange(e, sp, rio);
        await db.SaveChangesAsync();
        return (e, sp, rio);
    }

    private static DadosRestaurante Dados(string cnpj, string nome = "Cantina") =>
        new(nome, cnpj, "Rua A, 10", "São Paulo", "sp", null);

    [Fact]
    public async Task RH_cadastra_restaurante_novo_para_uma_filial_e_cuida_dos_acessos()
    {
        var (e, sp, _) = await EmpresaAsync();
        var cnpj = NovoCnpj();
        var (id, erro) = await Servico.CadastrarAsync(e.Id, Dados(cnpj), new DadosConvenio(true, true, [sp.Id], Inicio));

        Assert.Null(erro);
        await using var db = pg.NovoContexto();
        var c = await db.Convenios.Include(x => x.Restaurante).Include(x => x.Filiais).SingleAsync(x => x.Id == id);
        Assert.Equal("SP", c.Restaurante!.Uf);
        Assert.Equal(e.Id, c.Restaurante.CriadoPorEmpresaId);
        Assert.Equal([sp.Id], c.Filiais.Select(f => f.FilialId));
        Assert.True(await Servico.PodeGerenciarAcessosAsync(e.Id, c.RestauranteId));
    }

    [Fact]
    public async Task CNPJ_ja_existente_reaproveita_o_restaurante_e_tira_os_acessos_do_RH()
    {
        var (a, _, _) = await EmpresaAsync();
        var (b, _, _) = await EmpresaAsync();
        var cnpj = NovoCnpj();
        var (idA, _) = await Servico.CadastrarAsync(a.Id, Dados(cnpj), new DadosConvenio(true, false, [], Inicio));

        var achado = await Servico.BuscarPorCnpjAsync(b.Id, cnpj);
        Assert.NotNull(achado);
        Assert.Null(achado.ConvenioDaEmpresa);

        var (idB, erro) = await Servico.CadastrarAsync(b.Id, Dados(cnpj, "Outro nome"), new DadosConvenio(true, false, [], Inicio));
        Assert.Null(erro);

        await using var db = pg.NovoContexto();
        Assert.Equal(1, await db.Restaurantes.CountAsync(r => r.Cnpj == cnpj));
        Assert.Equal("Cantina", (await db.Restaurantes.SingleAsync(r => r.Cnpj == cnpj)).Nome); // não sobrescreve
        var restauranteId = (await db.Convenios.SingleAsync(c => c.Id == idA)).RestauranteId;
        // Agora atende duas empresas: o RH que criou não cuida mais dos acessos do caixa.
        Assert.False(await Servico.PodeGerenciarAcessosAsync(a.Id, restauranteId));
        Assert.False(await Servico.PodeGerenciarAcessosAsync(b.Id, restauranteId));

        var (_, repetido) = await Servico.CadastrarAsync(b.Id, Dados(cnpj), new DadosConvenio(true, false, [], Inicio));
        Assert.Equal("Este restaurante já é conveniado com a sua empresa.", repetido);
        Assert.NotNull(idB);
    }

    [Fact]
    public async Task Recusa_filial_de_outra_empresa_e_convenio_sem_opcao()
    {
        var (a, _, _) = await EmpresaAsync();
        var (_, deOutra, _) = await EmpresaAsync();
        Assert.Equal("Filial inválida.", (await Servico.CadastrarAsync(a.Id, Dados(NovoCnpj()), new DadosConvenio(true, false, [deOutra.Id], Inicio))).Erro);
        Assert.Equal("Marque pelo menos uma opção: comer no local ou entrega.",
            (await Servico.CadastrarAsync(a.Id, Dados(NovoCnpj()), new DadosConvenio(false, false, [], Inicio))).Erro);
    }

    [Fact]
    public async Task Entrega_so_para_filial_atendida_mas_no_local_vale_para_todos()
    {
        var (e, sp, rio) = await EmpresaAsync();
        var (convenioId, _) = await Servico.CadastrarAsync(e.Id, Dados(NovoCnpj()), new DadosConvenio(true, true, [sp.Id], Inicio));

        Guid carioca, paulista, pratoId;
        await using (var db = pg.NovoContexto())
        {
            var r = (await db.Convenios.Include(c => c.Restaurante).SingleAsync(c => c.Id == convenioId)).Restaurante!;
            r.PedidosAte = new TimeOnly(10, 30);
            var prato = new Prato { RestauranteId = r.Id, Nome = "Marmita" };
            var c1 = new Colaborador { EmpresaId = e.Id, FilialId = rio.Id, Nome = "Carioca", Matricula = "1" };
            var c2 = new Colaborador { EmpresaId = e.Id, FilialId = sp.Id, Nome = "Paulista", Matricula = "2" };
            db.AddRange(prato, c1, c2);
            await db.SaveChangesAsync();
            (carioca, paulista, pratoId) = (c1.Id, c2.Id, prato.Id);
        }

        var fabrica = new FabricaDeTeste(pg);
        var cardapio = new CardapioService(fabrica);
        var pedidos = new PedidoService(fabrica, cardapio, _relogio);

        var doCarioca = Assert.Single(await cardapio.ConveniadosAsync(carioca, _relogio.GetUtcNow()));
        Assert.False(doCarioca.DaMinhaFilial);
        Assert.False(doCarioca.AceitaPedidoAgora);
        Assert.True(doCarioca.Presencial);
        Assert.Contains("não entrega na sua filial", (await pedidos.PedirAsync(carioca, new PedidoNovo(pratoId, null))).Erro);

        var doPaulista = Assert.Single(await cardapio.ConveniadosAsync(paulista, _relogio.GetUtcNow()));
        Assert.True(doPaulista.DaMinhaFilial);
        Assert.True(doPaulista.AceitaPedidoAgora);
        Assert.Null((await pedidos.PedirAsync(paulista, new PedidoNovo(pratoId, null))).Erro);
    }
}
