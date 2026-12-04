using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Shared;

namespace Rangu.Infrastructure;

/// <summary>Um prato no cardápio de uma data.</summary>
public sealed record ItemCardapio(Prato Prato, bool Esgotado);

/// <summary>
/// Regras do cardápio. Cada método abre e fecha o próprio contexto,
/// então pode ser usado direto pelas telas do Blazor Server.
/// </summary>
public sealed class CardapioService(IDbContextFactory<RanguDbContext> banco)
{
    public const int TamanhoMaximoFoto = 4 * 1024 * 1024;

    /// <summary>O que o restaurante serve na data, na ordem do nome. Esgotados vêm marcados (o app mostra riscado).</summary>
    public async Task<List<ItemCardapio>> DoDiaAsync(Guid restauranteId, DateOnly data, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var pratos = await db.Pratos.AsNoTracking()
            .Where(p => p.RestauranteId == restauranteId && p.Ativo)
            .ToListAsync(ct);
        var ids = pratos.Select(p => p.Id).ToList();
        var marcas = await db.PratosNaData.AsNoTracking()
            .Where(m => m.Data == data && ids.Contains(m.PratoId))
            .ToDictionaryAsync(m => m.PratoId, ct);

        return pratos
            .Where(p => p.ApareceEm(data, marcas.ContainsKey(p.Id)))
            .OrderBy(p => p.Nome, StringComparer.Create(Regras.PtBr, ignoreCase: true))
            .Select(p => new ItemCardapio(p, marcas.TryGetValue(p.Id, out var m) && m.Esgotado))
            .ToList();
    }

    /// <summary>
    /// Restaurantes com convênio vigente com a empresa do colaborador, cada um com o cardápio da data.
    /// Colaborador desligado não vê nada.
    /// </summary>
    public async Task<List<RestauranteConveniado>> ConveniadosAsync(Guid colaboradorId, DateOnly data, CancellationToken ct = default)
    {
        List<Convenio> convenios;
        await using (var db = await banco.CreateDbContextAsync(ct))
        {
            var empresaId = await db.Colaboradores.Where(c => c.Id == colaboradorId && c.Ativo)
                .Select(c => (Guid?)c.EmpresaId).FirstOrDefaultAsync(ct);
            if (empresaId is null) return [];
            convenios = (await db.Convenios.AsNoTracking().Include(c => c.Restaurante)
                    .Where(c => c.EmpresaId == empresaId && c.Restaurante!.Ativo).ToListAsync(ct))
                .Where(c => c.VigenteEm(data))
                .OrderBy(c => c.Restaurante!.Nome, StringComparer.Create(Regras.PtBr, ignoreCase: true))
                .ToList();
        }

        var lista = new List<RestauranteConveniado>();
        foreach (var c in convenios)
        {
            var r = c.Restaurante!;
            var pratos = (await DoDiaAsync(r.Id, data, ct))
                .OrderBy(i => i.Esgotado) // esgotados por último
                .Select(i => new PratoDoCardapio(
                    i.Prato.Id, i.Prato.Nome, i.Prato.Descricao, i.Prato.Itens, i.Prato.Preco,
                    i.Prato.ImagemId is { } img ? $"imagens/{img}?mini=true" : null,
                    i.Prato.ImagemId is { } img2 ? $"imagens/{img2}" : null,
                    i.Esgotado))
                .ToList();
            lista.Add(new RestauranteConveniado(r.Id, r.Nome, r.Endereco, r.Telefone, c.Presencial, c.Delivery, pratos));
        }
        return lista;
    }

    /// <summary>Coloca ou tira um prato do dia de uma data.</summary>
    public async Task IncluirNoDiaAsync(Guid restauranteId, Guid pratoId, DateOnly data, bool incluir, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var prato = await PratoDoRestauranteAsync(db, restauranteId, pratoId, ct);
        if (prato.Disponibilidade != DisponibilidadePrato.DatasEscolhidas)
            throw new InvalidOperationException("Só o prato do dia é escolhido por data.");

        var marca = await db.PratosNaData.FindAsync([pratoId, data], ct);
        if (incluir && marca is null) db.PratosNaData.Add(new PratoNaData { PratoId = pratoId, Data = data });
        if (!incluir && marca is not null) db.PratosNaData.Remove(marca);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Marca ou desmarca "esgotado" em uma data, sem mexer no resto do cardápio.</summary>
    public async Task MarcarEsgotadoAsync(Guid restauranteId, Guid pratoId, DateOnly data, bool esgotado, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var prato = await PratoDoRestauranteAsync(db, restauranteId, pratoId, ct);
        var marca = await db.PratosNaData.FindAsync([pratoId, data], ct);

        if (marca is null)
        {
            if (esgotado) db.PratosNaData.Add(new PratoNaData { PratoId = pratoId, Data = data, Esgotado = true });
        }
        else if (!esgotado && prato.Disponibilidade != DisponibilidadePrato.DatasEscolhidas)
        {
            db.PratosNaData.Remove(marca); // para pratos fixos, a linha só existia para dizer "esgotado"
        }
        else
        {
            marca.Esgotado = esgotado;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Guarda uma foto já reduzida pelo navegador. Aceita só JPEG.</summary>
    public async Task<Guid> SalvarImagemAsync(byte[] conteudo, byte[] miniatura, CancellationToken ct = default)
    {
        if (!EhJpeg(conteudo) || !EhJpeg(miniatura)) throw new ArgumentException("A foto precisa estar em JPEG.");
        if (conteudo.Length > TamanhoMaximoFoto) throw new ArgumentException("A foto é grande demais.");

        await using var db = await banco.CreateDbContextAsync(ct);
        var imagem = new Imagem { Conteudo = conteudo, Miniatura = miniatura };
        db.Imagens.Add(imagem);
        await db.SaveChangesAsync(ct);
        return imagem.Id;
    }

    /// <summary>Apaga uma foto que não é mais usada por nenhum prato.</summary>
    public async Task ApagarImagemSemUsoAsync(Guid imagemId, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        if (await db.Pratos.AnyAsync(p => p.ImagemId == imagemId, ct)) return;
        await db.Imagens.Where(i => i.Id == imagemId).ExecuteDeleteAsync(ct);
    }

    public static bool EhJpeg(byte[] b) => b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    private static async Task<Prato> PratoDoRestauranteAsync(RanguDbContext db, Guid restauranteId, Guid pratoId, CancellationToken ct) =>
        await db.Pratos.FirstOrDefaultAsync(p => p.Id == pratoId && p.RestauranteId == restauranteId, ct)
        ?? throw new InvalidOperationException("Prato não encontrado.");
}
