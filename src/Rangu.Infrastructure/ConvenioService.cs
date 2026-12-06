using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Shared;

namespace Rangu.Infrastructure;

/// <summary>Dados do restaurante preenchidos pelo RH (ou pelo próprio restaurante).</summary>
public sealed record DadosRestaurante(string Nome, string Cnpj, string? Endereco, string Cidade, string? Uf, string? Telefone, string? WhatsApp = null);

/// <summary>Regras do convênio: onde vale e o que inclui.</summary>
public sealed record DadosConvenio(bool Presencial, bool Delivery, List<Guid> Filiais, DateOnly Inicio);

/// <summary>Resultado da busca por CNPJ antes de cadastrar.</summary>
public sealed record RestauranteEncontrado(Restaurante Restaurante, Convenio? ConvenioDaEmpresa);

/// <summary>
/// Restaurantes conveniados vistos pelo RH de uma empresa. O RH cadastra o restaurante (ou reaproveita, se o CNPJ já existe
/// porque ele atende outra empresa) e o convênio, que pode valer para filiais escolhidas.
/// </summary>
public sealed class ConvenioService(IDbContextFactory<RanguDbContext> banco)
{
    public async Task<RestauranteEncontrado?> BuscarPorCnpjAsync(Guid empresaId, string cnpj, CancellationToken ct = default)
    {
        var doc = Regras.SoDigitos(cnpj);
        await using var db = await banco.CreateDbContextAsync(ct);
        var r = await db.Restaurantes.AsNoTracking().FirstOrDefaultAsync(x => x.Cnpj == doc, ct);
        if (r is null) return null;
        var conv = await db.Convenios.AsNoTracking().FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.RestauranteId == r.Id, ct);
        return new RestauranteEncontrado(r, conv);
    }

    /// <summary>Cria o convênio; se o restaurante ainda não existe, cria também. Devolve o id do convênio, ou o erro.</summary>
    public async Task<(Guid? ConvenioId, string? Erro)> CadastrarAsync(Guid empresaId, DadosRestaurante dados, DadosConvenio convenio, CancellationToken ct = default)
    {
        var doc = Regras.SoDigitos(dados.Cnpj);
        if (doc.Length != 14) return (null, "O CNPJ precisa ter 14 dígitos.");
        if (ValidarConvenio(convenio) is { } erroConv) return (null, erroConv);

        await using var db = await banco.CreateDbContextAsync(ct);
        if (await FiliaisInvalidasAsync(db, empresaId, convenio.Filiais, ct)) return (null, "Filial inválida.");

        var r = await db.Restaurantes.FirstOrDefaultAsync(x => x.Cnpj == doc, ct);
        if (r is null)
        {
            if (ValidarRestaurante(dados) is { } erro) return (null, erro);
            r = new Restaurante { Nome = "", Cnpj = doc, CriadoPorEmpresaId = empresaId };
            Aplicar(r, dados);
            db.Restaurantes.Add(r);
        }
        else if (await db.Convenios.AnyAsync(c => c.EmpresaId == empresaId && c.RestauranteId == r.Id, ct))
        {
            return (null, "Este restaurante já é conveniado com a sua empresa.");
        }

        var c = new Convenio { EmpresaId = empresaId, RestauranteId = r.Id };
        AplicarConvenio(c, convenio);
        db.Convenios.Add(c);
        await db.SaveChangesAsync(ct);
        return (c.Id, null);
    }

    /// <summary>Atualiza os dados do restaurante e as regras do convênio. Devolve o erro, ou null.</summary>
    public async Task<string?> SalvarAsync(Guid empresaId, Guid convenioId, DadosRestaurante dados, DadosConvenio convenio, CancellationToken ct = default)
    {
        if (ValidarRestaurante(dados) is { } erro) return erro;
        if (ValidarConvenio(convenio) is { } erroConv) return erroConv;

        await using var db = await banco.CreateDbContextAsync(ct);
        var c = await db.Convenios.Include(x => x.Restaurante).Include(x => x.Filiais)
            .FirstOrDefaultAsync(x => x.Id == convenioId && x.EmpresaId == empresaId, ct);
        if (c is null) return "Convênio não encontrado.";
        if (await FiliaisInvalidasAsync(db, empresaId, convenio.Filiais, ct)) return "Filial inválida.";

        Aplicar(c.Restaurante!, dados with { Cnpj = c.Restaurante!.Cnpj }); // o CNPJ não muda
        AplicarConvenio(c, convenio);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Encerra (ontem foi o último dia) ou reativa o convênio.</summary>
    public async Task AtivarAsync(Guid empresaId, Guid convenioId, bool ativo, DateOnly hoje, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var c = await db.Convenios.FirstAsync(x => x.Id == convenioId && x.EmpresaId == empresaId, ct);
        c.Ativo = ativo;
        c.Fim = ativo ? null : hoje.AddDays(-1) < c.Inicio ? c.Inicio : hoje.AddDays(-1);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// O RH só cuida dos acessos do caixa se a própria empresa cadastrou o restaurante e ele não atende outras empresas.
    /// Senão, quem tivesse a senha do caixa veria os colaboradores das outras empresas.
    /// </summary>
    public async Task<bool> PodeGerenciarAcessosAsync(Guid empresaId, Guid restauranteId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        return await db.Restaurantes.AnyAsync(r => r.Id == restauranteId && r.CriadoPorEmpresaId == empresaId, ct)
               && !await db.Convenios.AnyAsync(c => c.RestauranteId == restauranteId && c.EmpresaId != empresaId, ct);
    }

    private static string? ValidarRestaurante(DadosRestaurante d) =>
        string.IsNullOrWhiteSpace(d.Nome) ? "Informe o nome do restaurante."
        : string.IsNullOrWhiteSpace(d.Cidade) ? "Informe a cidade do restaurante."
        : d.Uf is { Length: > 0 } uf && uf.Trim().Length != 2 ? "Use a sigla do estado (ex.: SP)."
        : !string.IsNullOrWhiteSpace(d.WhatsApp) && !WhatsApp.Valido(d.WhatsApp) ? "WhatsApp inválido: use DDD + número, ex.: (11) 98765-4321."
        : null;

    private static string? ValidarConvenio(DadosConvenio c) =>
        !c.Presencial && !c.Delivery ? "Marque pelo menos uma opção: comer no local ou entrega." : null;

    private static async Task<bool> FiliaisInvalidasAsync(RanguDbContext db, Guid empresaId, List<Guid> filiais, CancellationToken ct) =>
        filiais.Count > 0 && await db.Filiais.CountAsync(f => filiais.Contains(f.Id) && f.EmpresaId == empresaId, ct) != filiais.Distinct().Count();

    private static void Aplicar(Restaurante r, DadosRestaurante d)
    {
        r.Nome = d.Nome.Trim();
        r.Endereco = string.IsNullOrWhiteSpace(d.Endereco) ? null : d.Endereco.Trim();
        r.Cidade = d.Cidade.Trim();
        r.Uf = string.IsNullOrWhiteSpace(d.Uf) ? null : d.Uf.Trim().ToUpperInvariant();
        r.Telefone = string.IsNullOrWhiteSpace(d.Telefone) ? null : d.Telefone.Trim();
        r.WhatsApp = string.IsNullOrWhiteSpace(d.WhatsApp) ? null : d.WhatsApp.Trim();
    }

    private static void AplicarConvenio(Convenio c, DadosConvenio d)
    {
        c.Presencial = d.Presencial;
        c.Delivery = d.Delivery;
        c.Inicio = d.Inicio;
        c.Filiais.RemoveAll(f => !d.Filiais.Contains(f.FilialId));
        foreach (var id in d.Filiais.Distinct().Where(id => c.Filiais.All(f => f.FilialId != id)))
            c.Filiais.Add(new ConvenioFilial { ConvenioId = c.Id, FilialId = id });
    }
}
