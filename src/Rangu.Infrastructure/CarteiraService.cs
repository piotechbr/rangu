using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Shared;

namespace Rangu.Infrastructure;

/// <summary>Cliente de um restaurante cliente direto, como o restaurante vê no portal.</summary>
public record ClienteDoRestaurante(Guid Id, string Nome, string Celular, Guid? LocalId, string? Local, bool Ativo, bool AguardandoAcesso,
    string? CodigoAtivacao, int Pedidos);

/// <summary>Local onde o restaurante cliente direto entrega (empresa, prédio, bairro).</summary>
public record LocalDoRestaurante(Guid Id, string Nome, string? Endereco, bool Ativo, int Clientes);

/// <summary>
/// Restaurante cliente direto: vende só pelo app, para clientes próprios, sem convênio com empresa.
/// Por dentro, os clientes ficam numa "carteira" (uma empresa ligada ao restaurante, sem subsídio), os locais de entrega
/// são as filiais dela e um convênio só de entrega liga a carteira ao restaurante. Assim o app e os pedidos funcionam como sempre.
/// </summary>
public sealed class CarteiraService(IDbContextFactory<RanguDbContext> banco, TimeProvider relogio)
{
    public async Task<Empresa?> CarteiraAsync(Guid restauranteId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        return await db.Empresas.AsNoTracking().FirstOrDefaultAsync(e => e.RestauranteProprioId == restauranteId, ct);
    }

    /// <summary>Liga o modo cliente direto: cria (ou reativa) a carteira, um primeiro local de entrega e o convênio de entrega.</summary>
    public async Task<string?> AtivarAsync(Guid restauranteId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var r = await db.Restaurantes.FirstOrDefaultAsync(x => x.Id == restauranteId, ct);
        if (r is null) return "Restaurante não encontrado.";
        var hoje = Regras.DataEmBrasilia(relogio.GetUtcNow());

        var carteira = await db.Empresas.FirstOrDefaultAsync(e => e.RestauranteProprioId == restauranteId, ct);
        if (carteira is null)
        {
            if (await db.Empresas.AnyAsync(e => e.Cnpj == r.Cnpj, ct))
                return "Já existe uma empresa cliente com o CNPJ deste restaurante.";
            carteira = new Empresa
            {
                Nome = r.Nome, Cnpj = r.Cnpj, Codigo = await CodigoLivreAsync(db, r.Nome, ct),
                TipoLogin = TipoLoginColaborador.Celular, ValorSubsidio = 0, RestauranteProprioId = r.Id,
            };
            db.Empresas.Add(carteira);
            db.Filiais.Add(new Filial { EmpresaId = carteira.Id, Nome = "Principal", Endereco = r.Endereco, Cidade = r.Cidade, Uf = r.Uf });
        }
        carteira.Ativa = true;

        var convenio = await db.Convenios.FirstOrDefaultAsync(c => c.EmpresaId == carteira.Id && c.RestauranteId == r.Id, ct);
        if (convenio is null)
            db.Convenios.Add(convenio = new Convenio { EmpresaId = carteira.Id, RestauranteId = r.Id, Inicio = hoje });
        (convenio.Presencial, convenio.Delivery, convenio.PagadorPlataforma, convenio.Ativo, convenio.Fim) =
            (false, true, PagadorPlataforma.Restaurante, true, null);
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Desliga o modo cliente direto: os clientes deixam de entrar no app (nada é apagado).</summary>
    public async Task DesativarAsync(Guid restauranteId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var carteira = await db.Empresas.FirstOrDefaultAsync(e => e.RestauranteProprioId == restauranteId, ct);
        if (carteira is null) return;
        carteira.Ativa = false;
        await db.Convenios.Where(c => c.EmpresaId == carteira.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Ativo, false), ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<ClienteDoRestaurante>> ClientesAsync(Guid restauranteId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var lista = await db.Colaboradores.AsNoTracking()
            .Where(c => c.Empresa!.RestauranteProprioId == restauranteId)
            .Select(c => new
            {
                c.Id, c.Nome, c.Matricula, c.FilialId, Local = c.Filial!.Nome, c.Ativo, c.SenhaHash, c.CodigoAtivacao,
                Pedidos = db.Pedidos.Count(p => p.ColaboradorId == c.Id && p.Status == StatusPedido.Confirmado),
            })
            .ToListAsync(ct);
        return lista
            .Select(c => new ClienteDoRestaurante(c.Id, c.Nome, Celular.Formatar(c.Matricula), c.FilialId, c.Local, c.Ativo,
                c.SenhaHash is null, c.CodigoAtivacao, c.Pedidos))
            .OrderBy(c => c.Nome, StringComparer.Create(Regras.PtBr, true))
            .ToList();
    }

    /// <summary>O restaurante cadastra um cliente: devolve o código de primeiro acesso (o cliente cria a senha no app).</summary>
    public async Task<(string? Erro, string? Codigo)> NovoClienteAsync(Guid restauranteId, string? nome, string? celular, Guid? localId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var carteira = await db.Empresas.FirstOrDefaultAsync(e => e.RestauranteProprioId == restauranteId, ct);
        if (carteira is null) return ("Este restaurante não está no modo cliente direto.", null);
        nome = string.Join(' ', (nome ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (nome.Length < 3) return ("Informe o nome do cliente.", null);
        var numero = Celular.Normalizar(celular);
        if (numero == "") return ("Celular inválido: use DDD + número, ex.: (11) 98765-4321.", null);
        if (localId is null || !await db.Filiais.AnyAsync(f => f.Id == localId && f.EmpresaId == carteira.Id, ct))
            return ("Escolha o local de entrega.", null);
        if (await db.Colaboradores.AnyAsync(c => c.EmpresaId == carteira.Id && c.Matricula == numero, ct))
            return ("Já existe um cliente com este celular.", null);
        var c = new Colaborador { EmpresaId = carteira.Id, FilialId = localId, Nome = nome, Matricula = numero };
        db.Colaboradores.Add(c);
        await db.SaveChangesAsync(ct);
        return (null, c.CodigoAtivacao);
    }

    /// <summary>Bloqueia ou desbloqueia o cliente (bloqueado não entra no app nem pede).</summary>
    public async Task<bool> AlternarBloqueioAsync(Guid restauranteId, Guid clienteId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var c = await db.Colaboradores.FirstOrDefaultAsync(x => x.Id == clienteId && x.Empresa!.RestauranteProprioId == restauranteId, ct);
        if (c is null) return false;
        c.Ativo = !c.Ativo;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Novo código de acesso (o cliente esqueceu a senha): ele cria outra em "Primeiro acesso".</summary>
    public async Task<string?> NovoCodigoAsync(Guid restauranteId, Guid clienteId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var c = await db.Colaboradores.FirstOrDefaultAsync(x => x.Id == clienteId && x.Empresa!.RestauranteProprioId == restauranteId, ct);
        if (c is null) return null;
        (c.CodigoAtivacao, c.FalhasLogin, c.BloqueadoAte) = (Colaborador.NovoCodigoAtivacao(), 0, null);
        await db.SaveChangesAsync(ct);
        return c.CodigoAtivacao;
    }

    public async Task<List<LocalDoRestaurante>> LocaisAsync(Guid restauranteId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        return (await db.Filiais.AsNoTracking()
                .Where(f => f.Empresa!.RestauranteProprioId == restauranteId)
                .Select(f => new LocalDoRestaurante(f.Id, f.Nome, f.Endereco, f.Ativa, db.Colaboradores.Count(c => c.FilialId == f.Id && c.Ativo)))
                .ToListAsync(ct))
            .OrderByDescending(l => l.Ativo).ThenBy(l => l.Nome, StringComparer.Create(Regras.PtBr, true)).ToList();
    }

    /// <summary>Cria (id vazio) ou renomeia um local de entrega. Devolve o erro, ou null.</summary>
    public async Task<string?> SalvarLocalAsync(Guid restauranteId, Guid? id, string? nome, string? endereco, CancellationToken ct = default)
    {
        nome = (nome ?? "").Trim();
        if (nome.Length < 2) return "Informe o nome do local (ex.: Empresa X, Prédio Y).";
        if (nome.Length > 100) return "O nome pode ter até 100 letras.";
        await using var db = await banco.CreateDbContextAsync(ct);
        var carteira = await db.Empresas.FirstOrDefaultAsync(e => e.RestauranteProprioId == restauranteId, ct);
        if (carteira is null) return "Este restaurante não está no modo cliente direto.";
        if (await db.Filiais.AnyAsync(f => f.EmpresaId == carteira.Id && f.Id != id && f.Nome.ToLower() == nome.ToLower(), ct))
            return "Já existe um local com este nome.";
        var r = await db.Restaurantes.AsNoTracking().FirstAsync(x => x.Id == restauranteId, ct);
        var local = id is { } existente ? await db.Filiais.FirstOrDefaultAsync(f => f.Id == existente && f.EmpresaId == carteira.Id, ct) : null;
        if (id is not null && local is null) return "Local não encontrado.";
        if (local is null) db.Filiais.Add(local = new Filial { EmpresaId = carteira.Id, Nome = nome, Cidade = r.Cidade, Uf = r.Uf });
        local.Nome = nome;
        local.Endereco = string.IsNullOrWhiteSpace(endereco) ? null : endereco.Trim();
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Para de entregar num local (ou volta a entregar). Precisa sobrar pelo menos um local ativo.</summary>
    public async Task<string?> AlternarLocalAsync(Guid restauranteId, Guid localId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var local = await db.Filiais.FirstOrDefaultAsync(f => f.Id == localId && f.Empresa!.RestauranteProprioId == restauranteId, ct);
        if (local is null) return "Local não encontrado.";
        if (local.Ativa && !await db.Filiais.AnyAsync(f => f.EmpresaId == local.EmpresaId && f.Id != local.Id && f.Ativa, ct))
            return "Mantenha pelo menos um local de entrega ativo.";
        local.Ativa = !local.Ativa;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Código do link do restaurante (ex.: "cantina-da-ana"), sem acento e sem repetir.</summary>
    private static async Task<string> CodigoLivreAsync(RanguDbContext db, string nome, CancellationToken ct)
    {
        var semAcento = new string(nome.Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        var baseCodigo = string.Join('-', semAcento.Split(semAcento.Where(ch => !char.IsAsciiLetterOrDigit(ch)).Distinct().ToArray(),
            StringSplitOptions.RemoveEmptyEntries));
        if (baseCodigo.Length > 30) baseCodigo = baseCodigo[..30].Trim('-');
        if (baseCodigo == "") baseCodigo = "restaurante";
        var codigo = baseCodigo;
        for (var n = 2; await db.Empresas.AnyAsync(e => e.Codigo == codigo, ct); n++) codigo = $"{baseCodigo}-{n}";
        return codigo;
    }
}
