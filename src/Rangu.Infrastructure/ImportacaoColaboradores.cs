using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Rangu.Domain;

namespace Rangu.Infrastructure;

public enum AcaoImportacao { Criar, Atualizar, SemMudanca, Erro }

public record LinhaImportacao(
    int Linha,
    AcaoImportacao Acao,
    string Nome,
    string Matricula,
    string? Cpf,
    string? Setor,
    string? Filial,
    string? Email,
    string? Usuario,
    string? Erro = null);

public record AnaliseImportacao(List<LinhaImportacao> Linhas, string? ErroGeral = null)
{
    public int Criar => Linhas.Count(l => l.Acao == AcaoImportacao.Criar);
    public int Atualizar => Linhas.Count(l => l.Acao == AcaoImportacao.Atualizar);
    public int Erros => Linhas.Count(l => l.Acao == AcaoImportacao.Erro);
    public bool PodeAplicar => ErroGeral is null && Erros == 0 && Criar + Atualizar > 0;
}

/// <summary>
/// Importação de colaboradores por planilha (Excel). Primeiro analisa e mostra o que vai acontecer;
/// só grava depois que o RH confirma. A chave é a matrícula: existe → atualiza; não existe → cria.
/// </summary>
public class ImportacaoColaboradores(RanguDbContext db)
{
    public static readonly string[] Colunas = ["Nome", "Matrícula", "CPF", "Setor", "Filial", "E-mail", "Usuário"];

    public static byte[] Modelo()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Colaboradores");
        for (var i = 0; i < Colunas.Length; i++) ws.Cell(1, i + 1).Value = Colunas[i];
        ws.Row(1).Style.Font.Bold = true;
        ws.Cell(2, 1).Value = "Maria da Silva";
        ws.Cell(2, 2).Value = "1234";
        ws.Cell(2, 3).Value = "529.982.247-25";
        ws.Cell(2, 4).Value = "Produção";
        ws.Cell(2, 5).Value = "Matriz";
        ws.Cell(2, 6).Value = "maria@empresa.com.br";
        ws.Column(2).Style.NumberFormat.Format = "@";
        ws.Column(3).Style.NumberFormat.Format = "@";
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<AnaliseImportacao> AnalisarAsync(Guid empresaId, Stream planilha, CancellationToken ct = default)
    {
        List<(int Numero, Dictionary<string, string> Valores)> linhas;
        try
        {
            linhas = Ler(planilha);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AnaliseImportacao([], "Não foi possível ler a planilha. Use o modelo em Excel (.xlsx).");
        }
        if (linhas.Count == 0)
            return new AnaliseImportacao([], "A planilha está vazia ou sem o cabeçalho (Nome, Matrícula…).");
        if (!linhas[0].Valores.ContainsKey("nome") || !linhas[0].Valores.ContainsKey("matricula"))
            return new AnaliseImportacao([], "A primeira linha precisa ter os títulos das colunas, com pelo menos Nome e Matrícula.");

        var empresa = await db.Empresas.FirstAsync(e => e.Id == empresaId, ct);
        var existentes = await db.Colaboradores.Where(c => c.EmpresaId == empresaId).ToListAsync(ct);
        var porMatricula = existentes.ToDictionary(c => c.Matricula);
        var filiais = await db.Filiais.Where(f => f.EmpresaId == empresaId && f.Ativa).Select(f => new { f.Id, f.Nome }).ToListAsync(ct);
        if (filiais.Count == 0)
            return new AnaliseImportacao([], "Cadastre as filiais da empresa antes de importar (menu Filiais). A filial é obrigatória.");
        // Com uma filial só, a coluna pode ficar vazia.
        var filialUnica = filiais.Count == 1 ? filiais[0].Nome : null;

        var vistasMatricula = new HashSet<string>();
        var vistosCpf = new HashSet<string>();
        var resultado = new List<LinhaImportacao>();

        for (var i = 0; i < linhas.Count; i++)
        {
            var (numero, l) = linhas[i];
            string? V(string chave) => l.TryGetValue(chave, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

            var nome = V("nome") ?? "";
            var matricula = V("matricula") ?? "";
            var cpf = V("cpf") is { } c ? Regras.SoDigitos(c) : null;
            var setor = V("setor");
            var filial = V("filial");
            var filialAtual = porMatricula.TryGetValue(matricula, out var ja) ? filiais.FirstOrDefault(f => f.Id == ja.FilialId)?.Nome : null;
            filial ??= filialAtual ?? filialUnica;
            var email = V("e-mail") ?? V("email");
            var usuario = V("usuario")?.ToLowerInvariant();

            if (nome == "" && matricula == "" && cpf is null) continue; // linha em branco

            string? erro = null;
            if (nome == "") erro = "Falta o nome.";
            else if (matricula == "") erro = "Falta a matrícula.";
            else if (!vistasMatricula.Add(matricula)) erro = "Matrícula repetida na planilha.";
            else if (cpf is not null && !Regras.CpfValido(cpf)) erro = "CPF inválido.";
            else if (cpf is not null && !vistosCpf.Add(cpf)) erro = "CPF repetido na planilha.";
            else if (cpf is not null && existentes.Any(x => x.Cpf == cpf && x.Matricula != matricula)) erro = "CPF já cadastrado para outra matrícula.";
            else if (empresa.TipoLogin == TipoLoginColaborador.Cpf && cpf is null) erro = "Esta empresa entra pelo CPF: o CPF é obrigatório.";
            else if (empresa.TipoLogin == TipoLoginColaborador.Usuario && usuario is null) erro = "Esta empresa entra por usuário: a coluna Usuário é obrigatória.";
            else if (filial is null) erro = "Falta a filial.";
            else if (!filiais.Any(f => f.Nome.Equals(filial, StringComparison.OrdinalIgnoreCase))) erro = $"Filial \"{filial}\" não cadastrada.";

            AcaoImportacao acao;
            if (erro is not null) acao = AcaoImportacao.Erro;
            else if (!porMatricula.TryGetValue(matricula, out var atual)) acao = AcaoImportacao.Criar;
            else acao = atual.Nome == nome && atual.Cpf == (cpf ?? atual.Cpf) && atual.Setor == (setor ?? atual.Setor)
                        && atual.Email == (email ?? atual.Email) && atual.Usuario == (usuario ?? atual.Usuario) && atual.Ativo && string.Equals(filial, filialAtual, StringComparison.OrdinalIgnoreCase)
                ? AcaoImportacao.SemMudanca
                : AcaoImportacao.Atualizar;

            resultado.Add(new LinhaImportacao(numero, acao, nome, matricula, cpf, setor, filial, email, usuario, erro));
        }

        return new AnaliseImportacao(resultado);
    }

    /// <summary>Grava a análise confirmada. Quem estava desligado e aparece na planilha volta a ficar ativo.</summary>
    public async Task<(int criados, int atualizados)> AplicarAsync(Guid empresaId, AnaliseImportacao analise, CancellationToken ct = default)
    {
        if (!analise.PodeAplicar) throw new InvalidOperationException("Análise com erros não pode ser aplicada.");

        var existentes = await db.Colaboradores.Where(c => c.EmpresaId == empresaId).ToDictionaryAsync(c => c.Matricula, ct);
        var filiais = await db.Filiais.Where(f => f.EmpresaId == empresaId).ToListAsync(ct);
        Guid? FilialId(string? nome) => nome is null ? null : filiais.FirstOrDefault(f => f.Nome.Equals(nome, StringComparison.OrdinalIgnoreCase))?.Id;

        int criados = 0, atualizados = 0;
        foreach (var l in analise.Linhas)
        {
            switch (l.Acao)
            {
                case AcaoImportacao.Criar:
                    db.Colaboradores.Add(new Colaborador
                    {
                        EmpresaId = empresaId, Nome = l.Nome, Matricula = l.Matricula, Cpf = l.Cpf, Setor = l.Setor,
                        Email = l.Email, Usuario = l.Usuario, FilialId = FilialId(l.Filial),
                    });
                    criados++;
                    break;
                case AcaoImportacao.Atualizar when existentes.TryGetValue(l.Matricula, out var c):
                    c.Nome = l.Nome;
                    c.Cpf = l.Cpf ?? c.Cpf;
                    c.Setor = l.Setor ?? c.Setor;
                    c.Email = l.Email ?? c.Email;
                    c.Usuario = l.Usuario ?? c.Usuario;
                    c.FilialId = FilialId(l.Filial) ?? c.FilialId;
                    c.Ativo = true;
                    atualizados++;
                    break;
            }
        }
        await db.SaveChangesAsync(ct);
        return (criados, atualizados);
    }

    private static List<(int Numero, Dictionary<string, string> Valores)> Ler(Stream planilha)
    {
        using var wb = new XLWorkbook(planilha);
        var ws = wb.Worksheets.First();
        var usadas = ws.RangeUsed();
        if (usadas is null) return [];

        var cabecalho = usadas.FirstRow().Cells().Select(c => (c.Address.ColumnNumber, Nome: Normalizar(c.GetString()))).ToList();
        var linhas = new List<(int, Dictionary<string, string>)>();
        foreach (var row in usadas.RowsUsed().Skip(1))
        {
            var d = new Dictionary<string, string>();
            foreach (var (col, nome) in cabecalho)
            {
                if (nome == "") continue;
                var cel = row.WorksheetRow().Cell(col);
                // Números (matrícula/CPF digitados como número no Excel) viram texto sem ",0"
                d[nome] = cel.DataType == XLDataType.Number
                    ? cel.GetDouble().ToString("0", CultureInfo.InvariantCulture)
                    : cel.GetString();
            }
            linhas.Add((row.RowNumber(), d)); // número da linha como aparece no Excel
        }
        return linhas;
    }

    /// <summary>"Matrícula" → "matricula", "E-mail" → "e-mail", "Usuário" → "usuario".</summary>
    private static string Normalizar(string titulo)
    {
        var semAcento = new string(titulo.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
        return semAcento;
    }
}
