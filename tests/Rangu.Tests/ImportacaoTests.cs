using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Infrastructure;

namespace Rangu.Tests;

public class CpfTests
{
    [Theory]
    [InlineData("529.982.247-25", true)]
    [InlineData("52998224725", true)]
    [InlineData("529.982.247-24", false)]
    [InlineData("111.111.111-11", false)]
    [InlineData("123", false)]
    public void Valida_digitos(string cpf, bool valido) => Assert.Equal(valido, Regras.CpfValido(cpf));
}

public class ImportacaoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static MemoryStream Planilha(params object?[][] linhas)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Colaboradores");
        for (var r = 0; r < linhas.Length; r++)
            for (var c = 0; c < linhas[r].Length; c++)
                if (linhas[r][c] is { } v) ws.Cell(r + 1, c + 1).Value = XLCellValue.FromObject(v);
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    private async Task<Empresa> EmpresaAsync()
    {
        await using var db = pg.NovoContexto();
        var sufixo = Random.Shared.NextInt64(10_000_000_000_000, 99_999_999_999_999).ToString();
        var e = new Empresa { Nome = "Imp", Cnpj = sufixo, Codigo = "i" + sufixo, ValorSubsidio = 20 };
        db.Empresas.Add(e);
        db.Filiais.Add(new Filial { EmpresaId = e.Id, Nome = "Matriz" });
        db.Colaboradores.Add(new Colaborador { EmpresaId = e.Id, Nome = "Antigo Nome", Matricula = "10", Ativo = false });
        await db.SaveChangesAsync();
        return e;
    }

    [Fact]
    public async Task Analisa_cria_atualiza_e_aponta_erros_por_linha()
    {
        var e = await EmpresaAsync();
        await using var db = pg.NovoContexto();
        var imp = new ImportacaoColaboradores(db);

        var analise = await imp.AnalisarAsync(e.Id, Planilha(
            ["Nome", "Matrícula", "CPF", "Setor", "Filial"],
            ["Novo Nome", 10, null, "RH", "matriz"],          // atualiza (e reativa); matrícula numérica no Excel
            ["Maria", "20", "529.982.247-25", "Produção", null], // cria
            ["", "", null, null, null],                         // linha em branco: ignora
            ["José", "21", "111.111.111-11", null, null],       // CPF inválido
            ["Ana", "20", null, null, null],                    // matrícula repetida
            ["Bia", "22", null, null, "Filial X"]));            // filial inexistente

        Assert.Null(analise.ErroGeral);
        Assert.Equal(1, analise.Criar);
        Assert.Equal(1, analise.Atualizar);
        Assert.Equal(3, analise.Erros);
        Assert.False(analise.PodeAplicar);
        Assert.Equal("CPF inválido.", analise.Linhas.Single(l => l.Linha == 5).Erro);
        Assert.Equal("10", analise.Linhas.Single(l => l.Linha == 2).Matricula);
    }

    [Fact]
    public async Task Aplica_planilha_sem_erros()
    {
        var e = await EmpresaAsync();
        await using (var db = pg.NovoContexto())
        {
            var imp = new ImportacaoColaboradores(db);
            var analise = await imp.AnalisarAsync(e.Id, Planilha(
                ["nome", "matricula", "cpf", "setor", "filial", "e-mail"],
                ["Novo Nome", "10", null, "RH", "Matriz", null],
                ["Maria", "20", "52998224725", "Produção", null, "maria@x.com"]));
            Assert.True(analise.PodeAplicar);
            Assert.Equal((1, 1), await imp.AplicarAsync(e.Id, analise));
        }

        await using (var db = pg.NovoContexto())
        {
            var todos = await db.Colaboradores.Where(c => c.EmpresaId == e.Id).OrderBy(c => c.Matricula).ToListAsync();
            Assert.Equal(["Novo Nome", "Maria"], todos.Select(c => c.Nome));
            Assert.True(todos[0].Ativo);
            Assert.NotNull(todos[0].FilialId);
            Assert.Equal("52998224725", todos[1].Cpf);
            Assert.NotNull(todos[1].CodigoAtivacao);
        }
    }

    [Fact]
    public async Task Empresa_sem_filial_nao_importa_e_filial_em_branco_so_com_uma_filial()
    {
        var s = Random.Shared.NextInt64(10_000_000_000_000, 99_999_999_999_999).ToString();
        var e = new Empresa { Nome = "Sem filial", Cnpj = s, Codigo = "s" + s, ValorSubsidio = 20 };
        await using (var db = pg.NovoContexto())
        {
            db.Empresas.Add(e);
            await db.SaveChangesAsync();
        }
        var linhas = new object?[][] { ["Nome", "Matrícula", "Filial"], ["Maria", "20", null] };

        await using (var db = pg.NovoContexto())
            Assert.Contains("Cadastre as filiais", (await new ImportacaoColaboradores(db).AnalisarAsync(e.Id, Planilha(linhas))).ErroGeral);

        await using (var db = pg.NovoContexto())
        {
            db.Filiais.AddRange(new Filial { EmpresaId = e.Id, Nome = "Matriz" }, new Filial { EmpresaId = e.Id, Nome = "Campinas" });
            await db.SaveChangesAsync();
        }
        await using (var db = pg.NovoContexto())
        {
            var analise = await new ImportacaoColaboradores(db).AnalisarAsync(e.Id, Planilha(linhas));
            Assert.Equal("Falta a filial.", analise.Linhas.Single().Erro);
        }
    }

    [Fact]
    public async Task Planilha_sem_cabecalho_da_erro_claro()
    {
        var e = await EmpresaAsync();
        await using var db = pg.NovoContexto();
        var analise = await new ImportacaoColaboradores(db).AnalisarAsync(e.Id, Planilha(["Fulano", "123"]));
        Assert.NotNull(analise.ErroGeral);
    }
}
