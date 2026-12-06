using Microsoft.EntityFrameworkCore;
using Rangu.Domain;

namespace Rangu.Infrastructure;

public record LinhaFolha(string Matricula, string Nome, string? Cpf, string? Setor, int Refeicoes, decimal ValorDescontar);

/// <summary>O que uma empresa paga a um restaurante no mês (convênio), com a situação do pagamento.</summary>
public record LinhaAcerto(Guid EmpresaId, string Empresa, Guid RestauranteId, string Restaurante, int Refeicoes, decimal Total,
    StatusFechamento Status, DateOnly? DataPagamento, string? Comprovante);

/// <summary>Uma refeição do convênio no mês, para conferir o fechamento.</summary>
public record RefeicaoAcerto(DateTimeOffset Quando, string Colaborador, string Matricula, string? ParaTerceiro, OrigemConsumo Origem, decimal Valor);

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

    /// <summary>
    /// O que cada empresa paga a cada restaurante na competência. Mês aberto: contado na hora (as refeições ainda podem ser
    /// canceladas); mês fechado ou pago: os números do fechamento.
    /// </summary>
    public async Task<List<LinhaAcerto>> AcertosAsync(DateOnly competencia, Guid? empresaId = null, Guid? restauranteId = null, CancellationToken ct = default)
    {
        competencia = Regras.Competencia(competencia);
        var fim = competencia.AddMonths(1);
        var vivos = await db.Consumos.AsNoTracking()
            .Where(c => c.Data >= competencia && c.Data < fim && c.Status == StatusConsumo.Valido)
            .Where(c => empresaId == null || c.EmpresaId == empresaId)
            .Where(c => restauranteId == null || c.RestauranteId == restauranteId)
            // Clientes diretos do restaurante não têm acerto com empresa.
            .Where(c => !db.Empresas.Any(e => e.Id == c.EmpresaId && e.RestauranteProprioId != null))
            .GroupBy(c => new { c.EmpresaId, c.RestauranteId })
            .Select(g => new { g.Key.EmpresaId, g.Key.RestauranteId, Quantidade = g.Count(), Total = g.Sum(c => c.ValorSubsidio) })
            .ToListAsync(ct);
        var fechamentos = await db.Fechamentos.AsNoTracking()
            .Where(f => f.Competencia == competencia)
            .Where(f => empresaId == null || f.EmpresaId == empresaId)
            .Where(f => restauranteId == null || f.RestauranteId == restauranteId)
            .ToListAsync(ct);

        var pares = vivos.Select(v => (v.EmpresaId, v.RestauranteId))
            .Concat(fechamentos.Where(f => f.Status != StatusFechamento.Aberto).Select(f => (f.EmpresaId, f.RestauranteId)))
            .Distinct().ToList();
        var idsEmpresas = pares.Select(p => p.EmpresaId).Distinct().ToList();
        var idsRestaurantes = pares.Select(p => p.RestauranteId).Distinct().ToList();
        var empresas = await db.Empresas.AsNoTracking().Where(e => idsEmpresas.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Nome, ct);
        var restaurantes = await db.Restaurantes.AsNoTracking().Where(r => idsRestaurantes.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Nome, ct);

        return pares.Select(p =>
            {
                var f = fechamentos.FirstOrDefault(x => x.EmpresaId == p.EmpresaId && x.RestauranteId == p.RestauranteId);
                var v = vivos.FirstOrDefault(x => x.EmpresaId == p.EmpresaId && x.RestauranteId == p.RestauranteId);
                return f is { Status: not StatusFechamento.Aberto }
                    ? new LinhaAcerto(p.EmpresaId, empresas[p.EmpresaId], p.RestauranteId, restaurantes[p.RestauranteId], f.Quantidade, f.Total, f.Status, f.DataPagamento, f.Comprovante)
                    : new LinhaAcerto(p.EmpresaId, empresas[p.EmpresaId], p.RestauranteId, restaurantes[p.RestauranteId], v?.Quantidade ?? 0, v?.Total ?? 0, StatusFechamento.Aberto, null, null);
            })
            .OrderBy(l => l.Empresa, StringComparer.Create(Regras.PtBr, true))
            .ThenBy(l => l.Restaurante, StringComparer.Create(Regras.PtBr, true))
            .ToList();
    }

    /// <summary>As refeições de uma empresa num restaurante na competência, para conferir.</summary>
    public async Task<List<RefeicaoAcerto>> RefeicoesAsync(Guid empresaId, Guid restauranteId, DateOnly competencia, CancellationToken ct = default)
    {
        competencia = Regras.Competencia(competencia);
        var fim = competencia.AddMonths(1);
        var fechado = await db.Fechamentos.AsNoTracking().FirstOrDefaultAsync(f => f.EmpresaId == empresaId && f.RestauranteId == restauranteId
            && f.Competencia == competencia && f.Status != StatusFechamento.Aberto, ct);
        return await db.Consumos.AsNoTracking()
            .Where(c => c.EmpresaId == empresaId && c.RestauranteId == restauranteId)
            .Where(c => fechado != null ? c.FechamentoId == fechado.Id : c.Data >= competencia && c.Data < fim && c.Status == StatusConsumo.Valido)
            .OrderBy(c => c.RegistradoEm)
            .Select(c => new RefeicaoAcerto(c.RegistradoEm, c.Colaborador!.Nome, c.Colaborador.Matricula, c.ParaTerceiro, c.Origem, c.ValorSubsidio))
            .ToListAsync(ct);
    }

    /// <summary>A empresa fecha o mês com o restaurante: os números param de mudar e fica pronto para pagar. Devolve o erro, ou null.</summary>
    public async Task<string?> FecharAsync(Guid empresaId, Guid restauranteId, DateOnly competencia, CancellationToken ct = default)
    {
        competencia = Regras.Competencia(competencia);
        if (competencia >= Regras.Competencia(Regras.DataEmBrasilia(relogio.GetUtcNow())))
            return "Só dá para fechar depois que o mês terminar.";
        await GerarAsync(competencia, empresaId, ct);
        var f = await db.Fechamentos.FirstOrDefaultAsync(x => x.EmpresaId == empresaId && x.RestauranteId == restauranteId && x.Competencia == competencia, ct);
        if (f is null) return "Nenhuma refeição neste mês.";
        if (f.Status != StatusFechamento.Aberto) return null; // já fechado
        f.Status = StatusFechamento.Aprovado;
        f.AprovadoEm = relogio.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Volta o mês para aberto (antes de pagar), para recalcular se alguma refeição mudou.</summary>
    public Task<string?> ReabrirAsync(Guid empresaId, Guid restauranteId, DateOnly competencia, CancellationToken ct = default) =>
        MudarAsync(empresaId, restauranteId, competencia, StatusFechamento.Aprovado, f =>
        {
            f.Status = StatusFechamento.Aberto;
            f.AprovadoEm = null;
        }, "Só dá para reabrir um mês fechado e ainda não pago.", ct);

    /// <summary>A empresa informa que pagou o restaurante (o pagamento é feito fora do sistema).</summary>
    public Task<string?> RegistrarPagamentoAsync(Guid empresaId, Guid restauranteId, DateOnly competencia, DateOnly dia, string? comprovante, CancellationToken ct = default)
    {
        comprovante = string.IsNullOrWhiteSpace(comprovante) ? null : comprovante.Trim();
        if (comprovante?.Length > Fechamento.TamanhoComprovante)
            return Task.FromResult<string?>($"O comprovante pode ter até {Fechamento.TamanhoComprovante} letras.");
        if (dia > Regras.DataEmBrasilia(relogio.GetUtcNow()))
            return Task.FromResult<string?>("A data do pagamento não pode ser no futuro.");
        return MudarAsync(empresaId, restauranteId, competencia, StatusFechamento.Aprovado, f =>
        {
            f.Status = StatusFechamento.Pago;
            f.PagoEm = relogio.GetUtcNow();
            f.DataPagamento = dia;
            f.Comprovante = comprovante;
        }, "Feche o mês antes de registrar o pagamento.", ct);
    }

    /// <summary>Desfaz um pagamento registrado por engano: o mês volta para fechado, a pagar.</summary>
    public Task<string?> DesfazerPagamentoAsync(Guid empresaId, Guid restauranteId, DateOnly competencia, CancellationToken ct = default) =>
        MudarAsync(empresaId, restauranteId, competencia, StatusFechamento.Pago, f =>
        {
            f.Status = StatusFechamento.Aprovado;
            (f.PagoEm, f.DataPagamento, f.Comprovante) = (null, null, null);
        }, "Este mês não tem pagamento registrado.", ct);

    private async Task<string?> MudarAsync(Guid empresaId, Guid restauranteId, DateOnly competencia, StatusFechamento esperado,
        Action<Fechamento> mudar, string erro, CancellationToken ct)
    {
        competencia = Regras.Competencia(competencia);
        var f = await db.Fechamentos.FirstOrDefaultAsync(x => x.EmpresaId == empresaId && x.RestauranteId == restauranteId && x.Competencia == competencia, ct);
        if (f?.Status != esperado) return erro;
        mudar(f);
        await db.SaveChangesAsync(ct);
        return null;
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
