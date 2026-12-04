using Microsoft.EntityFrameworkCore;
using Rangu.Domain;

namespace Rangu.Infrastructure;

public record LinhaFolha(string Matricula, string Nome, string? Cpf, string? Setor, int Refeicoes, decimal ValorDescontar);

public record RefeicaoTerceiro(DateOnly Data, string ParaQuem, string PedidoPor, string Matricula, string Restaurante, decimal Valor);

/// <summary>Fechamento mensal: o que cada restaurante cobra de cada empresa, e o que a empresa desconta na folha.</summary>
public class FechamentoService(RanguDbContext db, TimeProvider relogio)
{
    /// <summary>
    /// Gera (ou atualiza, enquanto aberto) os fechamentos da competência.
    /// Entram só consumos válidos; contestados ficam de fora até serem resolvidos.
    /// </summary>
    public async Task<List<Fechamento>> GerarAsync(DateOnly competencia, Guid? empresaId = null, CancellationToken ct = default)
    {
        competencia = Regras.Competencia(competencia);
        var fim = competencia.AddMonths(1);
        var agora = relogio.GetUtcNow();

        var consumos = await db.Consumos
            .Where(c => c.Data >= competencia && c.Data < fim && c.Status == StatusConsumo.Valido)
            .Where(c => empresaId == null || c.EmpresaId == empresaId)
            .ToListAsync(ct);

        var existentes = await db.Fechamentos
            .Where(f => f.Competencia == competencia && (empresaId == null || f.EmpresaId == empresaId))
            .ToListAsync(ct);

        // Consumos contestados/cancelados depois de entrar num fechamento ainda aberto saem dele.
        var abertos = existentes.Where(f => f.Status == StatusFechamento.Aberto).Select(f => f.Id).ToList();
        await db.Consumos
            .Where(c => c.FechamentoId != null && abertos.Contains(c.FechamentoId.Value) && c.Status != StatusConsumo.Valido)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.FechamentoId, (Guid?)null), ct);

        var resultado = new List<Fechamento>();
        foreach (var grupo in consumos.GroupBy(c => (c.EmpresaId, c.RestauranteId)))
        {
            var fechamento = existentes.FirstOrDefault(f => f.EmpresaId == grupo.Key.EmpresaId && f.RestauranteId == grupo.Key.RestauranteId);
            if (fechamento is null)
            {
                fechamento = new Fechamento { EmpresaId = grupo.Key.EmpresaId, RestauranteId = grupo.Key.RestauranteId, Competencia = competencia };
                db.Fechamentos.Add(fechamento);
            }
            else if (fechamento.Status != StatusFechamento.Aberto)
            {
                resultado.Add(fechamento);
                continue; // já em revisão/aprovado: não muda mais
            }

            var itens = grupo.Where(c => c.FechamentoId is null || c.FechamentoId == fechamento.Id).ToList();
            foreach (var c in itens) c.FechamentoId = fechamento.Id;
            fechamento.Quantidade = itens.Count;
            fechamento.Total = itens.Sum(c => c.ValorSubsidio);
            fechamento.GeradoEm = agora;
            resultado.Add(fechamento);
        }

        await db.SaveChangesAsync(ct);
        return resultado;
    }

    public async Task<bool> MudarStatusAsync(Guid fechamentoId, StatusFechamento novo, CancellationToken ct = default)
    {
        var f = await db.Fechamentos.FindAsync([fechamentoId], ct);
        if (f is null) return false;

        var permitido = (f.Status, novo) switch
        {
            (StatusFechamento.Aberto, StatusFechamento.EmRevisao) => true,
            (StatusFechamento.EmRevisao, StatusFechamento.Aberto) => true,
            (StatusFechamento.EmRevisao, StatusFechamento.Aprovado) => true,
            (StatusFechamento.Aprovado, StatusFechamento.Pago) => true,
            _ => false,
        };
        if (!permitido) return false;

        f.Status = novo;
        if (novo == StatusFechamento.Aprovado) f.AprovadoEm = relogio.GetUtcNow();
        if (novo == StatusFechamento.Pago) f.PagoEm = relogio.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>O que a empresa desconta de cada colaborador na competência (todos os restaurantes).</summary>
    public async Task<List<LinhaFolha>> ExportacaoFolhaAsync(Guid empresaId, DateOnly competencia, CancellationToken ct = default)
    {
        competencia = Regras.Competencia(competencia);
        var fim = competencia.AddMonths(1);

        var linhas = await db.Consumos
            .Where(c => c.EmpresaId == empresaId && c.Data >= competencia && c.Data < fim && c.Status == StatusConsumo.Valido)
            .GroupBy(c => new { c.ColaboradorId, c.Colaborador!.Matricula, c.Colaborador.Nome, c.Colaborador.Cpf, c.Colaborador.Setor })
            .Select(g => new LinhaFolha(g.Key.Matricula, g.Key.Nome, g.Key.Cpf, g.Key.Setor,
                g.Count(c => c.ParaTerceiro == null), g.Sum(c => c.ValorCobradoColaborador)))
            .ToListAsync(ct);

        // Quem só pediu para terceiros não tem nada a descontar: fica fora da folha.
        return linhas.Where(l => l.Refeicoes > 0 || l.ValorDescontar > 0).OrderBy(l => l.Nome).ToList();
    }

    /// <summary>Refeições pedidas para terceiros (convidados) na competência: a empresa paga, sem desconto na folha.</summary>
    public async Task<List<RefeicaoTerceiro>> TerceirosAsync(Guid empresaId, DateOnly competencia, CancellationToken ct = default)
    {
        competencia = Regras.Competencia(competencia);
        var fim = competencia.AddMonths(1);
        return await db.Consumos
            .Where(c => c.EmpresaId == empresaId && c.Data >= competencia && c.Data < fim && c.Status == StatusConsumo.Valido && c.ParaTerceiro != null)
            .OrderBy(c => c.Data).ThenBy(c => c.RegistradoEm)
            .Select(c => new RefeicaoTerceiro(c.Data, c.ParaTerceiro!, c.Colaborador!.Nome, c.Colaborador.Matricula, c.Restaurante!.Nome, c.ValorSubsidio))
            .ToListAsync(ct);
    }

    public static string ParaCsv(IEnumerable<LinhaFolha> linhas)
    {
        var sb = new System.Text.StringBuilder("Matricula;Nome;CPF;Setor;Refeicoes;ValorDescontar\n");
        foreach (var l in linhas)
            sb.Append($"{l.Matricula};{l.Nome};{l.Cpf};{l.Setor};{l.Refeicoes};{l.ValorDescontar.ToString("0.00", Regras.PtBr)}\n");
        return sb.ToString();
    }

    public static byte[] ParaExcel(IEnumerable<LinhaFolha> linhas, string empresa, DateOnly competencia, IReadOnlyList<RefeicaoTerceiro>? terceiros = null)
    {
        using var wb = new ClosedXML.Excel.XLWorkbook();
        var ws = wb.AddWorksheet("Folha");
        ws.Cell(1, 1).Value = $"{empresa} – refeições de {competencia.ToString("MMMM 'de' yyyy", Regras.PtBr)}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        string[] titulos = ["Matrícula", "Nome", "CPF", "Setor", "Refeições", "Valor a descontar"];
        for (var i = 0; i < titulos.Length; i++) ws.Cell(3, i + 1).Value = titulos[i];
        ws.Row(3).Style.Font.Bold = true;

        var r = 4;
        foreach (var l in linhas)
        {
            ws.Cell(r, 1).SetValue(l.Matricula);
            ws.Cell(r, 2).Value = l.Nome;
            ws.Cell(r, 3).Value = Regras.FormatarCpf(l.Cpf);
            ws.Cell(r, 4).Value = l.Setor;
            ws.Cell(r, 5).Value = l.Refeicoes;
            ws.Cell(r, 6).Value = l.ValorDescontar;
            r++;
        }
        ws.Cell(r, 4).Value = "Total";
        ws.Cell(r, 4).Style.Font.Bold = true;
        ws.Cell(r, 5).FormulaA1 = $"SUM(E4:E{r - 1})";
        ws.Cell(r, 6).FormulaA1 = $"SUM(F4:F{r - 1})";
        ws.Range(4, 6, r, 6).Style.NumberFormat.Format = "R$ #,##0.00";
        ws.Columns().AdjustToContents();

        if (terceiros is { Count: > 0 })
        {
            var wt = wb.AddWorksheet("Terceiros");
            wt.Cell(1, 1).Value = "Refeições para terceiros (a empresa paga; não descontar na folha)";
            wt.Cell(1, 1).Style.Font.Bold = true;
            string[] cab = ["Dia", "Para", "Pedido por", "Matrícula", "Restaurante", "Valor"];
            for (var i = 0; i < cab.Length; i++) wt.Cell(3, i + 1).Value = cab[i];
            wt.Row(3).Style.Font.Bold = true;
            var t = 4;
            foreach (var x in terceiros)
            {
                wt.Cell(t, 1).Value = x.Data.ToDateTime(TimeOnly.MinValue);
                wt.Cell(t, 2).Value = x.ParaQuem;
                wt.Cell(t, 3).Value = x.PedidoPor;
                wt.Cell(t, 4).SetValue(x.Matricula);
                wt.Cell(t, 5).Value = x.Restaurante;
                wt.Cell(t, 6).Value = x.Valor;
                t++;
            }
            wt.Range(4, 1, t, 1).Style.NumberFormat.Format = "dd/mm/yyyy";
            wt.Range(4, 6, t, 6).Style.NumberFormat.Format = "R$ #,##0.00";
            wt.Columns().AdjustToContents();
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
