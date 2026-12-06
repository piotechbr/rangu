using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rangu.Domain;
using Rangu.Shared;

namespace Rangu.Infrastructure;

public sealed record ResultadoPedido(MeuPedido? Pedido, string? Erro)
{
    public static ResultadoPedido Falha(string erro) => new(null, erro);
}

/// <summary>Linha da lista de pedidos do restaurante.</summary>
public sealed record PedidoParaRestaurante(
    Guid Id, string Colaborador, string Matricula, string? Setor, string Empresa, string Local,
    string Prato, string? Observacao, decimal ValorAPagar, StatusPedido Status, DateTimeOffset CriadoEm, string? ParaTerceiro,
    DateTimeOffset? NaoRecebidoEm = null, DateTimeOffset? PagoEm = null);

/// <summary>
/// Pedidos de entrega. Um para si por colaborador por dia (e, se o restaurante aceitar, outros para terceiros), até o horário limite.
/// O pedido usa o benefício do dia (cria um consumo), então entra no fechamento e bloqueia o QR naquele dia.
/// </summary>
public sealed class PedidoService(IDbContextFactory<RanguDbContext> banco, CardapioService cardapio, TimeProvider relogio)
{
    public async Task<ResultadoPedido> PedirAsync(Guid colaboradorId, PedidoNovo novo, CancellationToken ct = default)
    {
        var agora = relogio.GetUtcNow();
        var hoje = Regras.DataEmBrasilia(agora);
        var observacao = string.IsNullOrWhiteSpace(novo.Observacao) ? null : novo.Observacao.Trim();
        if (observacao?.Length > Pedido.TamanhoObservacao)
            return ResultadoPedido.Falha($"A observação pode ter até {Pedido.TamanhoObservacao} letras.");
        var terceiro = string.IsNullOrWhiteSpace(novo.ParaTerceiro) ? null : string.Join(' ', novo.ParaTerceiro.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (novo.ParaTerceiro is not null && terceiro is null)
            return ResultadoPedido.Falha("Informe o nome (ou a empresa) da pessoa que vai receber.");
        if (terceiro?.Length > Pedido.TamanhoTerceiro)
            return ResultadoPedido.Falha($"O nome pode ter até {Pedido.TamanhoTerceiro} letras.");

        await using var db = await banco.CreateDbContextAsync(ct);
        var colaborador = await db.Colaboradores.Include(c => c.Empresa).Include(c => c.Filial)
            .FirstOrDefaultAsync(c => c.Id == colaboradorId, ct);
        if (colaborador is not { Ativo: true, Empresa.Ativa: true })
            return ResultadoPedido.Falha("Seu acesso ao benefício está inativo. Fale com o RH.");
        var empresa = colaborador.Empresa!;

        // Pedido especial: sem prato do cardápio; o colaborador descreve o que quer na observação.
        var especial = novo.PratoId is null;
        Prato? prato = null;
        Restaurante? restaurante;
        if (especial)
        {
            restaurante = await db.Restaurantes.FirstOrDefaultAsync(r => r.Id == novo.RestauranteId && r.Ativo, ct);
            if (restaurante is null) return ResultadoPedido.Falha("Restaurante não encontrado.");
            if (!restaurante.AceitaPedidoEspecial) return ResultadoPedido.Falha($"{restaurante.Nome} não aceita pedido especial.");
            if (observacao is null) return ResultadoPedido.Falha("Descreva o seu pedido especial.");
        }
        else
        {
            prato = await db.Pratos.Include(p => p.Restaurante).FirstOrDefaultAsync(p => p.Id == novo.PratoId, ct);
            if (prato?.Restaurante is not { Ativo: true } r) return ResultadoPedido.Falha("Prato não encontrado.");
            restaurante = r;
        }

        var convenios = (await db.Convenios.Include(v => v.Filiais)
                .Where(v => v.EmpresaId == empresa.Id && v.RestauranteId == restaurante.Id && v.Delivery).ToListAsync(ct))
            .Where(v => v.VigenteEm(hoje)).ToList();
        if (convenios.Count == 0 || restaurante.PedidosAte is null)
            return ResultadoPedido.Falha($"{restaurante.Nome} não faz entrega para a {empresa.Nome}.");
        // A entrega vai para a filial do colaborador: só vale se o convênio atende essa filial.
        var convenio = convenios.FirstOrDefault(v => v.AtendeFilial(colaborador.FilialId));
        if (convenio is null)
            return ResultadoPedido.Falha($"{restaurante.Nome} não entrega na sua filial. No local, o benefício vale normalmente.");
        if (Regras.HoraEmBrasilia(agora) > restaurante.PedidosAte)
            return ResultadoPedido.Falha($"Os pedidos de hoje em {restaurante.Nome} encerraram às {Regras.Hora(restaurante.PedidosAte)}.");

        if (prato is not null)
        {
            var doDia = await cardapio.DoDiaAsync(restaurante.Id, hoje, ct);
            var item = doDia.FirstOrDefault(i => i.Prato.Id == prato.Id);
            if (item is null) return ResultadoPedido.Falha("Este prato não está no cardápio de hoje.");
            if (item.Esgotado) return ResultadoPedido.Falha("Este prato esgotou. Escolha outro.");
        }

        if (terceiro is not null && !restaurante.AceitaTerceiros)
            return ResultadoPedido.Falha($"{restaurante.Nome} não aceita pedidos para outras pessoas.");
        // Para si: um por dia (o benefício do dia). Para outra pessoa: quantos quiser, dentro do limite do restaurante.
        if (terceiro is null && await JaTemPedidoOuUsoAsync(db, colaboradorId, hoje, ct) is { } motivo)
            return ResultadoPedido.Falha(motivo);
        // Com limite diário, trava a linha do restaurante até gravar: dois pedidos ao mesmo tempo não passam do limite.
        await using var transacao = restaurante.LimitePedidosDia is null ? null : await db.Database.BeginTransactionAsync(ct);
        if (transacao is not null)
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM rangu.\"Restaurantes\" WHERE \"Id\" = {restaurante.Id} FOR UPDATE", ct);
        if (restaurante.LimitePedidosDia is { } limite
            && await db.Pedidos.CountAsync(x => x.RestauranteId == restaurante.Id && x.Data == hoje && x.Status == StatusPedido.Confirmado, ct) >= limite)
            return ResultadoPedido.Falha($"{restaurante.Nome} já recebeu todos os pedidos que aceita hoje.");

        // O benefício cobre o prato até o valor do subsídio; o que passar, o colaborador paga na entrega.
        // Pedido especial não tem preço: conta como uma refeição do benefício; se passar, o restaurante combina a diferença.
        var subsidio = prato?.Preco is { } preco ? Math.Min(preco, empresa.ValorSubsidio) : empresa.ValorSubsidio;
        var consumo = new Consumo
        {
            EmpresaId = empresa.Id,
            RestauranteId = restaurante.Id,
            ColaboradorId = colaborador.Id,
            ConvenioId = convenio.Id,
            RegistradoEm = agora,
            Data = hoje,
            ValorSubsidio = subsidio,
            ValorCobradoColaborador = terceiro is null ? Regras.CobrancaDoColaborador(empresa, subsidio) : 0, // convidado: a empresa paga
            Origem = OrigemConsumo.Pedido,
            ParaTerceiro = terceiro,
        };
        var pedido = new Pedido
        {
            EmpresaId = empresa.Id,
            RestauranteId = restaurante.Id,
            ColaboradorId = colaborador.Id,
            FilialId = colaborador.FilialId,
            PratoId = prato?.Id,
            Especial = especial,
            NomePrato = prato?.Nome ?? Pedido.NomeEspecial,
            Itens = prato?.Itens ?? [],
            Preco = prato?.Preco,
            Observacao = observacao,
            // Cliente direto: só o local (a "empresa" é a carteira do próprio restaurante).
            LocalEntrega = colaborador.Filial is { } f ? empresa.ClienteDireto ? f.Nome : $"{empresa.Nome} – {f.Nome}" : empresa.Nome,
            ValorAPagar = prato?.Preco is { } p2 ? Math.Max(0, p2 - empresa.ValorSubsidio) : 0,
            Data = hoje,
            CriadoEm = agora,
            ConsumoId = consumo.Id,
            ParaTerceiro = terceiro,
        };
        db.Consumos.Add(consumo);
        db.Pedidos.Add(pedido);
        try
        {
            await db.SaveChangesAsync(ct);
            if (transacao is not null) await transacao.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Dois toques ao mesmo tempo (ou QR lido no mesmo instante): o banco deixou passar só um.
            return ResultadoPedido.Falha("Você já tem um pedido ou já usou o benefício hoje.");
        }
        return new ResultadoPedido(ParaColaborador(pedido, restaurante, agora), null);
    }

    /// <summary>
    /// Pedidos confirmados de hoje que ainda não foram entregues: o do próprio colaborador primeiro, depois os para terceiros.
    /// Passado o horário de entrega, o pedido fica mais um tempo na tela (para avisar que não chegou) e depois só no histórico.
    /// </summary>
    public async Task<List<MeuPedido>> DeHojeAsync(Guid colaboradorId, CancellationToken ct = default)
    {
        var agora = relogio.GetUtcNow();
        var hoje = Regras.DataEmBrasilia(agora);
        await using var db = await banco.CreateDbContextAsync(ct);
        var pedidos = await db.Pedidos.AsNoTracking().Include(p => p.Restaurante)
            .Where(p => p.ColaboradorId == colaboradorId && p.Data == hoje && p.Status == StatusPedido.Confirmado)
            .OrderBy(p => p.ParaTerceiro != null).ThenBy(p => p.CriadoEm).ToListAsync(ct);
        var hora = Regras.HoraEmBrasilia(agora);
        return pedidos.Where(p => p.Restaurante!.EntregaAs is not { } entrega || hora <= entrega || hora - entrega <= JanelaNaoRecebido)
            .Select(p => ParaColaborador(p, p.Restaurante!, agora)).ToList();
    }

    /// <summary>O colaborador cancela o próprio pedido, só no dia e até o horário limite. Devolve o erro, ou null.</summary>
    public async Task<string?> CancelarAsync(Guid colaboradorId, Guid pedidoId, CancellationToken ct = default)
    {
        var agora = relogio.GetUtcNow();
        await using var db = await banco.CreateDbContextAsync(ct);
        var pedido = await db.Pedidos.Include(p => p.Restaurante)
            .FirstOrDefaultAsync(p => p.Id == pedidoId && p.ColaboradorId == colaboradorId, ct);
        if (pedido is null || pedido.Status == StatusPedido.Cancelado) return "Pedido não encontrado.";
        if (!PodeCancelar(pedido, pedido.Restaurante!, agora))
            return $"Não dá mais para cancelar: o limite era {Regras.Hora(pedido.Restaurante!.LimiteCancelamento)}. Fale com o restaurante.";

        pedido.Status = StatusPedido.Cancelado;
        pedido.CanceladoEm = agora;
        // Pedido e uso do benefício cancelados juntos, na mesma gravação.
        var consumo = await db.Consumos.FirstOrDefaultAsync(c => c.Id == pedido.ConsumoId, ct);
        if (consumo is { FechamentoId: null }) consumo.Status = StatusConsumo.Cancelado;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Por quanto tempo depois do horário de entrega o pedido continua na tela do colaborador.</summary>
    public static readonly TimeSpan JanelaNaoRecebido = TimeSpan.FromHours(2);

    /// <summary>
    /// O colaborador avisa que a entrega não chegou. Só no dia, depois do horário de entrega.
    /// O pedido e o uso do benefício continuam valendo: o restaurante vê o aviso e resolve com o colaborador.
    /// </summary>
    public async Task<string?> AvisarNaoRecebidoAsync(Guid colaboradorId, Guid pedidoId, CancellationToken ct = default)
    {
        var agora = relogio.GetUtcNow();
        await using var db = await banco.CreateDbContextAsync(ct);
        var pedido = await db.Pedidos.Include(p => p.Restaurante)
            .FirstOrDefaultAsync(p => p.Id == pedidoId && p.ColaboradorId == colaboradorId, ct);
        if (pedido is null || pedido.Status == StatusPedido.Cancelado) return "Pedido não encontrado.";
        if (pedido.NaoRecebidoEm is not null) return null; // já avisou
        if (!PodeAvisarNaoRecebido(pedido, pedido.Restaurante!, agora))
            return pedido.Data != Regras.DataEmBrasilia(agora)
                ? "Só dá para avisar no dia do pedido. Fale com o restaurante."
                : $"A entrega está marcada para as {Regras.Hora(pedido.Restaurante!.EntregaAs ?? pedido.Restaurante.PedidosAte)}. Se não chegar, avise depois desse horário.";
        pedido.NaoRecebidoEm = agora;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Como os clientes do restaurante cliente direto aparecem na lista de pedidos (no lugar da empresa).</summary>
    public const string NomeClientesDiretos = "Clientes diretos";

    /// <summary>O restaurante marca (ou desmarca) que recebeu o valor a pagar na entrega.</summary>
    public async Task<bool> MarcarPagoAsync(Guid restauranteId, Guid pedidoId, bool pago, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        var p = await db.Pedidos.FirstOrDefaultAsync(x => x.Id == pedidoId && x.RestauranteId == restauranteId && x.Status == StatusPedido.Confirmado, ct);
        if (p is null) return false;
        p.PagoEm = pago ? relogio.GetUtcNow() : null;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Pedidos do restaurante na data, para a lista e a impressão.</summary>
    public async Task<List<PedidoParaRestaurante>> DoRestauranteAsync(Guid restauranteId, DateOnly data, CancellationToken ct = default)
    {
        await using var db = await banco.CreateDbContextAsync(ct);
        return (await db.Pedidos.AsNoTracking()
                .Where(p => p.RestauranteId == restauranteId && p.Data == data)
                .Select(p => new PedidoParaRestaurante(p.Id, p.Colaborador!.Nome, p.Colaborador.Matricula, p.Colaborador.Setor,
                    p.Empresa!.RestauranteProprioId != null ? NomeClientesDiretos : p.Empresa.Nome, p.LocalEntrega, p.NomePrato, p.Observacao, p.ValorAPagar,
                    p.Status, p.CriadoEm, p.ParaTerceiro, p.NaoRecebidoEm, p.PagoEm))
                .ToListAsync(ct))
            .OrderBy(p => p.Local, StringComparer.Create(Regras.PtBr, true))
            .ThenBy(p => p.Colaborador, StringComparer.Create(Regras.PtBr, true))
            .ToList();
    }

    private static async Task<string?> JaTemPedidoOuUsoAsync(RanguDbContext db, Guid colaboradorId, DateOnly hoje, CancellationToken ct)
    {
        var uso = await db.Consumos.AsNoTracking().Include(c => c.Restaurante)
            .FirstOrDefaultAsync(c => c.ColaboradorId == colaboradorId && c.Data == hoje && c.Status != StatusConsumo.Cancelado && c.ParaTerceiro == null, ct);
        if (uso is null) return null;
        return uso.Origem == OrigemConsumo.Pedido
            ? "Você já fez o pedido de hoje. Para trocar, cancele o pedido atual."
            : $"O benefício de hoje já foi usado em {uso.Restaurante?.Nome} às {TimeZoneInfo.ConvertTime(uso.RegistradoEm, Regras.FusoBrasilia):HH:mm}.";
    }

    private static bool PodeCancelar(Pedido p, Restaurante r, DateTimeOffset agora) =>
        p.Status == StatusPedido.Confirmado
        && p.Data == Regras.DataEmBrasilia(agora)
        && r.LimiteCancelamento is { } limite && Regras.HoraEmBrasilia(agora) <= limite;

    private static bool PodeAvisarNaoRecebido(Pedido p, Restaurante r, DateTimeOffset agora)
    {
        if (p.Status != StatusPedido.Confirmado || p.Data != Regras.DataEmBrasilia(agora)) return false;
        // Depois do horário de entrega (sem horário de entrega: depois do fim dos pedidos).
        var entrega = r.EntregaAs ?? r.PedidosAte;
        return entrega is null || Regras.HoraEmBrasilia(agora) >= entrega.Value;
    }

    private static MeuPedido ParaColaborador(Pedido p, Restaurante r, DateTimeOffset agora) =>
        new(p.Id, r.Nome, p.NomePrato, p.Itens, p.Observacao, p.LocalEntrega,
            r.EntregaAs is null ? null : Regras.Hora(r.EntregaAs), Regras.Hora(r.PedidosAte), Regras.Hora(r.LimiteCancelamento),
            p.ValorAPagar, PodeCancelar(p, r, agora), p.ParaTerceiro, p.CriadoEm,
            WhatsApp.Numero(r.WhatsApp, r.Telefone),
            p.NaoRecebidoEm is null && PodeAvisarNaoRecebido(p, r, agora),
            p.NaoRecebidoEm);
}
