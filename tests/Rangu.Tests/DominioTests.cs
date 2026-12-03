using Rangu.Shared;
using Rangu.Domain;

namespace Rangu.Tests;

public class CodigoTemporarioTests
{
    private static readonly byte[] SegredoRfc = "12345678901234567890"u8.ToArray();

    [Fact]
    public void Gera_codigo_igual_ao_vetor_da_RFC()
    {
        // RFC 6238: T=1 (passo 1) → 94287082 → 6 dígitos "287082". Passo 1 com 60 s = instante 60..119.
        Assert.Equal("287082", CodigoTemporario.Gerar(SegredoRfc, DateTimeOffset.FromUnixTimeSeconds(60)));
    }

    [Fact]
    public void Aceita_minuto_anterior_e_recusa_dois_minutos_depois()
    {
        var segredo = CodigoTemporario.NovoSegredo();
        var t = DateTimeOffset.Parse("2026-12-03T15:00:10Z");
        var codigo = CodigoTemporario.Gerar(segredo, t);

        Assert.NotNull(CodigoTemporario.Validar(segredo, codigo, t));
        Assert.NotNull(CodigoTemporario.Validar(segredo, codigo, t.AddSeconds(60)));
        Assert.Null(CodigoTemporario.Validar(segredo, codigo, t.AddSeconds(150)));
    }

    [Fact]
    public void Recusa_codigo_de_outro_colaborador_e_lixo()
    {
        var t = DateTimeOffset.UtcNow;
        var codigo = CodigoTemporario.Gerar(CodigoTemporario.NovoSegredo(), t);
        Assert.Null(CodigoTemporario.Validar(CodigoTemporario.NovoSegredo(), codigo, t));
        Assert.Null(CodigoTemporario.Validar(CodigoTemporario.NovoSegredo(), "abc123", t));
        Assert.Null(CodigoTemporario.Validar(CodigoTemporario.NovoSegredo(), "12345", t));
    }

    [Fact]
    public void Le_o_proprio_QR_e_recusa_QR_alheio()
    {
        var id = Guid.NewGuid();
        Assert.True(CodigoTemporario.TentarLerQr(CodigoTemporario.ConteudoQr(id, "123456"), out var lido, out var codigo));
        Assert.Equal(id, lido);
        Assert.Equal("123456", codigo);

        Assert.False(CodigoTemporario.TentarLerQr("https://exemplo.com", out _, out _));
        Assert.False(CodigoTemporario.TentarLerQr("RANGU1:nao-e-guid:123456", out _, out _));
    }
}

public class RegrasTests
{
    private static Empresa Empresa(TipoCobrancaColaborador tipo, decimal valor) =>
        new() { Nome = "X", Cnpj = "1", Codigo = "x", ValorSubsidio = 25m, CobrancaColaborador = tipo, ValorCobranca = valor };

    [Theory]
    [InlineData(TipoCobrancaColaborador.Nenhuma, 0, 0)]
    [InlineData(TipoCobrancaColaborador.ValorFixo, 3, 3)]
    [InlineData(TipoCobrancaColaborador.ValorFixo, 40, 25)] // nunca cobra mais que o subsídio
    [InlineData(TipoCobrancaColaborador.Percentual, 20, 5)]
    [InlineData(TipoCobrancaColaborador.Percentual, 150, 25)]
    public void Cobranca_do_colaborador(TipoCobrancaColaborador tipo, decimal valor, decimal esperado) =>
        Assert.Equal(esperado, Regras.CobrancaDoColaborador(Empresa(tipo, valor), 25m));

    [Fact]
    public void Dia_e_o_de_Brasilia()
    {
        // 01:30 UTC do dia 4 ainda é 22:30 do dia 3 em Brasília
        Assert.Equal(new DateOnly(2026, 12, 3), Regras.DataEmBrasilia(DateTimeOffset.Parse("2026-12-04T01:30:00Z")));
    }
}
