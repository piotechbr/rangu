using Microsoft.EntityFrameworkCore;
using Rangu.Domain;

namespace Rangu.Infrastructure;

public record LinhaFolha(string Matricula, string Nome, string? Cpf, string? Setor, int Refeicoes, decimal ValorDescontar);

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
            .Select(g => new LinhaFolha(g.Key.Matricula, g.Key.Nome, g.Key.Cpf, g.Key.Setor, g.Count(), g.Sum(c => c.ValorCobradoColaborador)))
            .ToListAsync(ct);

        return linhas.OrderBy(l => l.Nome).ToList();
    }

    public static string ParaCsv(IEnumerable<LinhaFolha> linhas)
    {
        var sb = new System.Text.StringBuilder("Matricula;Nome;CPF;Setor;Refeicoes;ValorDescontar\n");
        var br = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        foreach (var l in linhas)
            sb.Append($"{l.Matricula};{l.Nome};{l.Cpf};{l.Setor};{l.Refeicoes};{l.ValorDescontar.ToString("0.00", br)}\n");
        return sb.ToString();
    }
}
