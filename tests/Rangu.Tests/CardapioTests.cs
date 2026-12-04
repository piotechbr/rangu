using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Infrastructure;

namespace Rangu.Tests;

public class FabricaDeTeste(PostgresFixture pg) : IDbContextFactory<RanguDbContext>
{
    public RanguDbContext CreateDbContext() => pg.NovoContexto();
}

public class CardapioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    // 2026-12-02 é quarta-feira.
    private static readonly DateOnly Quarta = new(2026, 12, 2);
    private static readonly DateOnly Quinta = new(2026, 12, 3);

    private CardapioService Servico => new(new FabricaDeTeste(pg));

    private async Task<(Restaurante r, Prato fixo, Prato feijoada, Prato doDia, Prato arquivado)> CenarioAsync()
    {
        await using var db = pg.NovoContexto();
        var sufixo = Random.Shared.NextInt64(10_000_000_000_000, 99_999_999_999_999).ToString();
        var r = new Restaurante { Nome = "Cantina", Cnpj = sufixo };
        var fixo = new Prato { RestauranteId = r.Id, Nome = "Marmita de frango", Itens = ["Arroz", "Feijão", "Frango"] };
        var feijoada = new Prato
        {
            RestauranteId = r.Id, Nome = "Feijoada", Disponibilidade = DisponibilidadePrato.DiasDaSemana,
            DiasSemana = Prato.Bit(DayOfWeek.Wednesday) | Prato.Bit(DayOfWeek.Saturday),
        };
        var doDia = new Prato { RestauranteId = r.Id, Nome = "Bife à parmegiana", Disponibilidade = DisponibilidadePrato.DatasEscolhidas };
        var arquivado = new Prato { RestauranteId = r.Id, Nome = "Antigo", Ativo = false };
        db.AddRange(r, fixo, feijoada, doDia, arquivado);
        await db.SaveChangesAsync();
        return (r, fixo, feijoada, doDia, arquivado);
    }

    private static string[] Nomes(List<ItemCardapio> itens) => itens.Select(i => i.Prato.Nome).ToArray();

    [Fact]
    public async Task Fixo_aparece_sempre_dia_da_semana_so_no_dia_e_arquivado_nunca()
    {
        var (r, _, _, _, _) = await CenarioAsync();
        Assert.Equal(["Feijoada", "Marmita de frango"], Nomes(await Servico.DoDiaAsync(r.Id, Quarta)));
        Assert.Equal(["Marmita de frango"], Nomes(await Servico.DoDiaAsync(r.Id, Quinta)));
    }

    [Fact]
    public async Task Prato_do_dia_so_aparece_nas_datas_escolhidas()
    {
        var (r, _, _, doDia, _) = await CenarioAsync();
        await Servico.IncluirNoDiaAsync(r.Id, doDia.Id, Quinta, true);
        await Servico.IncluirNoDiaAsync(r.Id, doDia.Id, Quinta, true); // repetir não duplica

        Assert.Contains("Bife à parmegiana", Nomes(await Servico.DoDiaAsync(r.Id, Quinta)));
        Assert.DoesNotContain("Bife à parmegiana", Nomes(await Servico.DoDiaAsync(r.Id, Quarta)));

        await Servico.IncluirNoDiaAsync(r.Id, doDia.Id, Quinta, false);
        Assert.DoesNotContain("Bife à parmegiana", Nomes(await Servico.DoDiaAsync(r.Id, Quinta)));
    }

    [Fact]
    public async Task Esgotado_vale_so_para_a_data_e_pode_voltar()
    {
        var (r, fixo, _, doDia, _) = await CenarioAsync();
        await Servico.IncluirNoDiaAsync(r.Id, doDia.Id, Quinta, true);
        await Servico.MarcarEsgotadoAsync(r.Id, fixo.Id, Quinta, true);
        await Servico.MarcarEsgotadoAsync(r.Id, doDia.Id, Quinta, true);

        var quinta = await Servico.DoDiaAsync(r.Id, Quinta);
        Assert.All(quinta, i => Assert.True(i.Esgotado));
        Assert.False((await Servico.DoDiaAsync(r.Id, Quarta)).Single(i => i.Prato.Id == fixo.Id).Esgotado);

        await Servico.MarcarEsgotadoAsync(r.Id, fixo.Id, Quinta, false);
        await Servico.MarcarEsgotadoAsync(r.Id, doDia.Id, Quinta, false);
        quinta = await Servico.DoDiaAsync(r.Id, Quinta);
        Assert.Equal(2, quinta.Count); // o prato do dia continua no dia depois de "voltou"
        Assert.All(quinta, i => Assert.False(i.Esgotado));
    }

    [Fact]
    public async Task Restaurante_nao_mexe_no_prato_de_outro()
    {
        var (_, fixo, _, doDia, _) = await CenarioAsync();
        var (outro, _, _, _, _) = await CenarioAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Servico.MarcarEsgotadoAsync(outro.Id, fixo.Id, Quinta, true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Servico.IncluirNoDiaAsync(outro.Id, doDia.Id, Quinta, true));
    }

    [Fact]
    public async Task Dia_editado_tira_prato_fixo_e_inclui_outro_so_naquele_dia()
    {
        var (r, fixo, feijoada, _, _) = await CenarioAsync();
        await Servico.IncluirNoDiaAsync(r.Id, fixo.Id, Quinta, false);   // tira a marmita fixa só na quinta
        await Servico.IncluirNoDiaAsync(r.Id, feijoada.Id, Quinta, true); // feijoada excepcional na quinta

        Assert.Equal(["Feijoada"], Nomes(await Servico.DoDiaAsync(r.Id, Quinta)));
        Assert.Equal(["Feijoada", "Marmita de frango"], Nomes(await Servico.DoDiaAsync(r.Id, Quarta))); // outros dias seguem a regra

        // Voltar ao normal apaga o ajuste.
        await Servico.IncluirNoDiaAsync(r.Id, fixo.Id, Quinta, true);
        await Servico.IncluirNoDiaAsync(r.Id, feijoada.Id, Quinta, false);
        Assert.Equal(["Marmita de frango"], Nomes(await Servico.DoDiaAsync(r.Id, Quinta)));
        await using var db = pg.NovoContexto();
        Assert.False(await db.PratosNaData.AnyAsync(m => m.PratoId == fixo.Id || m.PratoId == feijoada.Id));
    }

    [Fact]
    public async Task Foto_so_em_jpeg()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0, 0];
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0];
        await Assert.ThrowsAsync<ArgumentException>(() => Servico.SalvarImagemAsync(png, jpeg));
        var id = await Servico.SalvarImagemAsync(jpeg, jpeg);
        await Servico.ApagarImagemSemUsoAsync(id);
        await using var db = pg.NovoContexto();
        Assert.False(await db.Imagens.AnyAsync(i => i.Id == id));
    }
}
