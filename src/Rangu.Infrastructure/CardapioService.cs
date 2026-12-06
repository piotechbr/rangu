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
            .Where(p => p.ApareceEm(data, marcas.GetValueOrDefault(p.Id)?.Incluido))
            .OrderBy(p => p.Nome, StringComparer.Create(Regras.PtBr, ignoreCase: true))
            .Select(p => new ItemCardapio(p, marcas.TryGetValue(p.Id, out var m) && m.Esgotado))
            .ToList();
    }

    /// <summary>
    /// Restaurantes com convênio vigente com a empresa do colaborador, cada um com o cardápio da data.
    /// Colaborador desligado não vê nada.
    /// </summary>
    public async Task<List<RestauranteConveniado>> ConveniadosAsync(Guid colaboradorId, DateTimeOffset agora, CancellationToken ct = default)
    {
        var data = Regras.DataEmBrasilia(agora);
        var hora = Regras.HoraEmBrasilia(agora);
        List<Convenio> convenios;
        Guid? filialId;
        await using (var db = await banco.CreateDbContextAsync(ct))
        {
            var colaborador = await db.Colaboradores.AsNoTracking().Where(c => c.Id == colaboradorId && c.Ativo)
                .Select(c => new { c.EmpresaId, c.FilialId, Cidade = c.Filial != null ? c.Filial.Cidade : "" }).FirstOrDefaultAsync(ct);
            if (colaborador is null) return [];
            filialId = colaborador.FilialId;
            var texto = StringComparer.Create(Regras.PtBr, ignoreCase: true);
            // Primeiro os da filial (cidade) do colaborador; depois os de outras cidades, para quando ele estiver lá.
            convenios = (await db.Convenios.AsNoTracking().Include(c => c.Restaurante).Include(c => c.Filiais)
                    .Where(c => c.EmpresaId == colaborador.EmpresaId && c.Restaurante!.Ativo).ToListAsync(ct))
                .Where(c => c.VigenteEm(data))
                .OrderBy(c => !c.AtendeFilial(filialId))
                .ThenBy(c => !texto.Equals(c.Restaurante!.Cidade.Trim(), colaborador.Cidade.Trim()))
                .ThenBy(c => c.Restaurante!.CidadeUf, texto)
                .ThenBy(c => c.Restaurante!.Nome, texto)
                .ToList();
        }

        // Pedidos confirmados hoje em cada restaurante, para saber se já bateu o limite diário.
        var ids = convenios.Select(c => c.RestauranteId).ToList();
        Dictionary<Guid, int> pedidosHoje;
        await using (var db = await banco.CreateDbContextAsync(ct))
            pedidosHoje = await db.Pedidos.Where(p => ids.Contains(p.RestauranteId) && p.Data == data && p.Status == StatusPedido.Confirmado)
                .GroupBy(p => p.RestauranteId).ToDictionaryAsync(g => g.Key, g => g.Count(), ct);

        var lista = new List<RestauranteConveniado>();
        foreach (var c in convenios)
        {
            var r = c.Restaurante!;
            var daMinhaFilial = c.AtendeFilial(filialId);
            var pratos = (await DoDiaAsync(r.Id, data, ct))
                .OrderBy(i => i.Esgotado) // esgotados por último
                .Select(i => new PratoDoCardapio(
                    i.Prato.Id, i.Prato.Nome, i.Prato.Descricao, i.Prato.Itens, i.Prato.Preco,
                    i.Prato.ImagemId is { } img ? $"imagens/{img}?mini=true" : null,
                    i.Prato.ImagemId is { } img2 ? $"imagens/{img2}" : null,
                    i.Esgotado))
                .ToList();
            // Entrega só para quem é de uma filial atendida pelo convênio (a marmita vai para a filial dele).
            var recebePedidos = c.Delivery && daMinhaFilial && r.PedidosAte is not null;
            var lotado = recebePedidos && r.LimitePedidosDia is { } max && pedidosHoje.GetValueOrDefault(r.Id) >= max;
            lista.Add(new RestauranteConveniado(r.Id, r.Nome, r.Endereco, r.Telefone, r.CidadeUf, daMinhaFilial, c.Presencial, c.Delivery,
                recebePedidos ? Regras.Hora(r.PedidosAte) : null,
                recebePedidos ? Regras.Hora(r.LimiteCancelamento) : null,
                recebePedidos && r.EntregaAs is not null ? Regras.Hora(r.EntregaAs) : null,
                recebePedidos && hora <= r.PedidosAte && !lotado,
                lotado,
                recebePedidos && r.AceitaTerceiros,
                recebePedidos && r.AceitaPedidoEspecial,
                pratos,
                WhatsApp.Numero(r.WhatsApp, r.Telefone)));
        }
        return lista;
    }

    /// <summary>
    /// Põe ou tira qualquer prato do cardápio de uma data, sem mudar o cadastro: tirar a marmita fixa só na segunda,
    /// incluir a feijoada numa sexta, escolher o prato do dia.
    /// </summary>
    public Task IncluirNoDiaAsync(Guid restauranteId, Guid pratoId, DateOnly data, bool incluir, CancellationToken ct = default) =>
        AjustarDiaAsync(restauranteId, pratoId, data, (prato, m) =>
        {
            // Se o pedido coincide com a regra do prato, não precisa de ajuste.
            m.Incluido = incluir == prato.ApareceNaRegra(data) ? null : incluir;
            if (!incluir) m.Esgotado = false;
        }, ct);

    /// <summary>Marca ou desmarca "esgotado" em uma data, sem mexer no resto do cardápio.</summary>
    public Task MarcarEsgotadoAsync(Guid restauranteId, Guid pratoId, DateOnly data, bool esgotado, CancellationToken ct = default) =>
        AjustarDiaAsync(restauranteId, pratoId, data, (_, m) => m.Esgotado = esgotado, ct);

    private async Task AjustarDiaAsync(Guid restauranteId, Guid pratoId, DateOnly data, Action<Prato, PratoNaData> ajuste, CancellationToken ct)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var prato = await PratoDoRestauranteAsync(db, restauranteId, pratoId, ct);
        var marca = await db.PratosNaData.FindAsync([pratoId, data], ct);
        var nova = marca is null;
        marca ??= new PratoNaData { PratoId = pratoId, Data = data };
        ajuste(prato, marca);

        // Só guarda a linha enquanto ela muda alguma coisa.
        if (nova && !marca.SemEfeito) db.PratosNaData.Add(marca);
        if (!nova && marca.SemEfeito) db.PratosNaData.Remove(marca);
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
