using Rangu.Shared;
using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Infrastructure;
using Testcontainers.PostgreSql;

namespace Rangu.Tests;

/// <summary>Sobe um Postgres descartável no Docker uma vez para todos os testes de banco.</summary>
public class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        await using var db = NovoContexto();
        await db.Database.EnsureCreatedAsync();
    }

    public RanguDbContext NovoContexto() =>
        new(new DbContextOptionsBuilder<RanguDbContext>().UseNpgsql(_pg.GetConnectionString(), RanguDbContext.OpcoesNpgsql).Options);

    public Task DisposeAsync() => _pg.DisposeAsync().AsTask();
}

public class RelogioFixo(DateTimeOffset agora) : TimeProvider
{
    public DateTimeOffset Agora { get; set; } = agora;
    public override DateTimeOffset GetUtcNow() => Agora;
}

public class ConsumoServiceTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly Guid Leitor = Guid.NewGuid();
    private readonly RelogioFixo _relogio = new(DateTimeOffset.Parse("2026-12-03T15:00:00Z"));

    private async Task<(Empresa empresa, Restaurante restaurante, Colaborador colaborador)> CenarioAsync(
        decimal subsidio = 25m, bool convenio = true)
    {
        await using var db = pg.NovoContexto();
        var sufixo = Random.Shared.NextInt64(10_000_000_000_000, 99_999_999_999_999).ToString();
        var empresa = new Empresa
        {
            Nome = "Metalúrgica Teste", Cnpj = sufixo, Codigo = "e" + sufixo, ValorSubsidio = subsidio,
            CobrancaColaborador = TipoCobrancaColaborador.Percentual, ValorCobranca = 20,
        };
        var restaurante = new Restaurante { Nome = "Restaurante da Esquina", Cnpj = sufixo };
        var colaborador = new Colaborador { EmpresaId = empresa.Id, Nome = "Maria Souza", Matricula = "1234", Setor = "Produção" };
        db.AddRange(empresa, restaurante, colaborador);
        if (convenio)
            db.Convenios.Add(new Convenio { EmpresaId = empresa.Id, RestauranteId = restaurante.Id, Inicio = new DateOnly(2026, 1, 1) });
        await db.SaveChangesAsync();
        return (empresa, restaurante, colaborador);
    }

    private string Qr(Colaborador c) => CodigoTemporario.ConteudoQr(c.Id, CodigoTemporario.Gerar(c.SegredoCodigo, _relogio.Agora));

    [Fact]
    public async Task Registra_o_subsidio_e_a_cobranca_do_colaborador()
    {
        var (_, restaurante, colaborador) = await CenarioAsync();
        await using var db = pg.NovoContexto();

        var r = await new ConsumoService(db, _relogio).RegistrarPorQrAsync(restaurante.Id, Leitor, Qr(colaborador));

        Assert.True(r.Sucesso, r.Mensagem);
        Assert.Equal("Maria Souza", r.Colaborador!.Nome);
        var consumo = await db.Consumos.SingleAsync(c => c.Id == r.ConsumoId);
        Assert.Equal(25m, consumo.ValorSubsidio);
        Assert.Equal(5m, consumo.ValorCobradoColaborador);
        Assert.Equal(new DateOnly(2026, 12, 3), consumo.Data);
    }

    [Fact]
    public async Task Segundo_uso_no_mesmo_dia_e_recusado_mesmo_em_outro_restaurante()
    {
        var (empresa, restaurante, colaborador) = await CenarioAsync();
        await using (var db = pg.NovoContexto())
            Assert.True((await new ConsumoService(db, _relogio).RegistrarPorQrAsync(restaurante.Id, Leitor, Qr(colaborador))).Sucesso);

        var outro = new Restaurante { Nome = "Outro", Cnpj = Guid.NewGuid().ToString("N")[..14] };
        await using (var db = pg.NovoContexto())
        {
            db.Add(outro);
            db.Convenios.Add(new Convenio { EmpresaId = empresa.Id, RestauranteId = outro.Id, Inicio = new DateOnly(2026, 1, 1) });
            await db.SaveChangesAsync();
        }

        _relogio.Agora = _relogio.Agora.AddHours(3);
        await using (var db = pg.NovoContexto())
        {
            var r = await new ConsumoService(db, _relogio).RegistrarPorQrAsync(outro.Id, Leitor, Qr(colaborador));
            Assert.False(r.Sucesso);
            Assert.Equal(ErroConsumo.JaUsouHoje, r.Erro);
            Assert.Contains("Restaurante da Esquina", r.Mensagem);
        }

        // No dia seguinte pode de novo
        _relogio.Agora = _relogio.Agora.AddDays(1);
        await using (var db = pg.NovoContexto())
            Assert.True((await new ConsumoService(db, _relogio).RegistrarPorQrAsync(outro.Id, Leitor, Qr(colaborador))).Sucesso);
    }

    [Fact]
    public async Task Leituras_simultaneas_registram_um_so_uso()
    {
        var (_, restaurante, colaborador) = await CenarioAsync();
        var qr = Qr(colaborador);

        var tarefas = Enumerable.Range(0, 5).Select(async _ =>
        {
            await using var db = pg.NovoContexto();
            return await new ConsumoService(db, _relogio).RegistrarPorQrAsync(restaurante.Id, Leitor, qr);
        });
        var resultados = await Task.WhenAll(tarefas);

        Assert.Equal(1, resultados.Count(r => r.Sucesso));
        Assert.All(resultados.Where(r => !r.Sucesso), r => Assert.Equal(ErroConsumo.JaUsouHoje, r.Erro));
    }

    [Fact]
    public async Task QR_expirado_ou_sem_convenio_e_recusado()
    {
        var (_, restaurante, colaborador) = await CenarioAsync();
        var qrAntigo = Qr(colaborador);
        _relogio.Agora = _relogio.Agora.AddMinutes(5);
        await using (var db = pg.NovoContexto())
            Assert.Equal(ErroConsumo.CodigoExpirado,
                (await new ConsumoService(db, _relogio).RegistrarPorQrAsync(restaurante.Id, Leitor, qrAntigo)).Erro);

        var (_, semConvenio, outroColab) = await CenarioAsync(convenio: false);
        await using (var db = pg.NovoContexto())
            Assert.Equal(ErroConsumo.SemConvenio,
                (await new ConsumoService(db, _relogio).RegistrarPorQrAsync(semConvenio.Id, Leitor, Qr(outroColab))).Erro);
    }

    [Fact]
    public async Task Matricula_e_codigo_digitados_funcionam()
    {
        var (_, restaurante, colaborador) = await CenarioAsync();
        var codigo = CodigoTemporario.Gerar(colaborador.SegredoCodigo, _relogio.Agora);
        await using var db = pg.NovoContexto();

        var r = await new ConsumoService(db, _relogio).RegistrarPorCodigoAsync(restaurante.Id, Leitor, " 1234 ", codigo);

        Assert.True(r.Sucesso, r.Mensagem);
        Assert.Equal(colaborador.Id, r.Colaborador!.Id);
    }

    [Fact]
    public async Task Fechamento_soma_o_mes_e_exporta_a_folha()
    {
        var (empresa, restaurante, colaborador) = await CenarioAsync();
        for (var dia = 0; dia < 3; dia++)
        {
            _relogio.Agora = DateTimeOffset.Parse("2026-12-01T15:00:00Z").AddDays(dia);
            await using var db = pg.NovoContexto();
            Assert.True((await new ConsumoService(db, _relogio).RegistrarPorQrAsync(restaurante.Id, Leitor, Qr(colaborador))).Sucesso);
        }

        await using (var db = pg.NovoContexto())
        {
            var servico = new FechamentoService(db, _relogio);
            var f = Assert.Single(await servico.GerarAsync(new DateOnly(2026, 12, 15), empresa.Id));
            Assert.Equal(3, f.Quantidade);
            Assert.Equal(75m, f.Total);

            var folha = Assert.Single(await servico.ExportacaoFolhaAsync(empresa.Id, new DateOnly(2026, 12, 1)));
            Assert.Equal(3, folha.Refeicoes);
            Assert.Equal(15m, folha.ValorDescontar);
        }
    }

    [Fact]
    public async Task Empresa_fecha_o_mes_registra_o_pagamento_e_o_restaurante_ve()
    {
        var (empresa, restaurante, colaborador) = await CenarioAsync();
        for (var dia = 0; dia < 2; dia++)
        {
            _relogio.Agora = DateTimeOffset.Parse("2026-11-03T15:00:00Z").AddDays(dia);
            await using var db = pg.NovoContexto();
            Assert.True((await new ConsumoService(db, _relogio).RegistrarPorQrAsync(restaurante.Id, Leitor, Qr(colaborador))).Sucesso);
        }
        var novembro = new DateOnly(2026, 11, 1);

        // Ainda em novembro: conta na hora, mas não deixa fechar.
        await using (var db = pg.NovoContexto())
        {
            var s = new FechamentoService(db, _relogio);
            var aberto = Assert.Single(await s.AcertosAsync(novembro, empresaId: empresa.Id));
            Assert.Equal((2, 50m, StatusFechamento.Aberto), (aberto.Refeicoes, aberto.Total, aberto.Status));
            Assert.NotNull(await s.FecharAsync(empresa.Id, restaurante.Id, novembro));
            Assert.NotNull(await s.RegistrarPagamentoAsync(empresa.Id, restaurante.Id, novembro, new DateOnly(2026, 11, 4), null)); // sem fechar
        }

        _relogio.Agora = DateTimeOffset.Parse("2026-12-05T15:00:00Z");
        await using (var db = pg.NovoContexto())
        {
            var s = new FechamentoService(db, _relogio);
            Assert.Null(await s.FecharAsync(empresa.Id, restaurante.Id, novembro));
            Assert.Equal(StatusFechamento.Aprovado, Assert.Single(await s.AcertosAsync(novembro, restauranteId: restaurante.Id)).Status);
            Assert.NotNull(await s.RegistrarPagamentoAsync(empresa.Id, restaurante.Id, novembro, new DateOnly(2026, 12, 9), null)); // futuro
            Assert.Null(await s.RegistrarPagamentoAsync(empresa.Id, restaurante.Id, novembro, new DateOnly(2026, 12, 4), "Pix 123"));
            Assert.Equal(2, (await s.RefeicoesAsync(empresa.Id, restaurante.Id, novembro)).Count);
        }

        await using (var db = pg.NovoContexto())
        {
            var s = new FechamentoService(db, _relogio);
            var pago = Assert.Single(await s.AcertosAsync(novembro, restauranteId: restaurante.Id));
            Assert.Equal((StatusFechamento.Pago, new DateOnly(2026, 12, 4), "Pix 123", 50m), (pago.Status, pago.DataPagamento, pago.Comprovante, pago.Total));
            Assert.NotNull(await s.ReabrirAsync(empresa.Id, restaurante.Id, novembro)); // pago não reabre
            Assert.Null(await s.DesfazerPagamentoAsync(empresa.Id, restaurante.Id, novembro));
            Assert.Null(await s.ReabrirAsync(empresa.Id, restaurante.Id, novembro));
            Assert.Equal(StatusFechamento.Aberto, Assert.Single(await s.AcertosAsync(novembro, empresaId: empresa.Id)).Status);
        }
    }
}
