using Rangu.Shared;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rangu.Domain;

namespace Rangu.Infrastructure;

public enum ErroConsumo
{
    CodigoInvalido,
    ColaboradorNaoEncontrado,
    ColaboradorInativo,
    SemConvenio,
    CodigoExpirado,
    JaUsouHoje,
}

public record ColaboradorIdentificado(Guid Id, string Nome, string Matricula, string? Setor, string? FotoUrl, string Empresa);

public record ResultadoConsumo(
    bool Sucesso,
    ErroConsumo? Erro,
    string Mensagem,
    ColaboradorIdentificado? Colaborador,
    Guid? ConsumoId,
    decimal ValorSubsidio,
    DateTimeOffset? UsoAnteriorEm = null);

/// <summary>Registra o uso do subsídio quando o restaurante lê o QR (ou digita matrícula + código).</summary>
public class ConsumoService(RanguDbContext db, TimeProvider relogio)
{
    public Task<ResultadoConsumo> RegistrarPorQrAsync(Guid restauranteId, Guid usuarioId, string conteudoQr, CancellationToken ct = default)
    {
        if (!CodigoTemporario.TentarLerQr(conteudoQr, out var colaboradorId, out var codigo))
            return Task.FromResult(Falha(ErroConsumo.CodigoInvalido, "Este QR code não é do RefeClub."));

        return RegistrarAsync(restauranteId, usuarioId, OrigemConsumo.QrCode, codigo,
            q => q.Where(c => c.Id == colaboradorId), ct);
    }

    public Task<ResultadoConsumo> RegistrarPorCodigoAsync(Guid restauranteId, Guid usuarioId, string matricula, string codigo, CancellationToken ct = default)
    {
        matricula = matricula.Trim();
        // A matrícula pode se repetir entre empresas: procura só nas empresas conveniadas com este restaurante
        // e o código de 6 dígitos (que só o colaborador certo gera) desempata.
        return RegistrarAsync(restauranteId, usuarioId, OrigemConsumo.CodigoDigitado, codigo.Trim(),
            q => q.Where(c => c.Matricula == matricula
                              && db.Convenios.Any(v => v.EmpresaId == c.EmpresaId && v.RestauranteId == restauranteId && v.Ativo)),
            ct);
    }

    private async Task<ResultadoConsumo> RegistrarAsync(
        Guid restauranteId, Guid usuarioId, OrigemConsumo origem, string codigo,
        Func<IQueryable<Colaborador>, IQueryable<Colaborador>> filtro, CancellationToken ct)
    {
        var agora = relogio.GetUtcNow();
        var hoje = Regras.DataEmBrasilia(agora);

        var candidatos = await filtro(db.Colaboradores.Include(c => c.Empresa)).Take(20).ToListAsync(ct);
        if (candidatos.Count == 0)
            return Falha(ErroConsumo.ColaboradorNaoEncontrado, "Colaborador não encontrado.");

        var colaborador = candidatos.FirstOrDefault(c => CodigoTemporario.Validar(c.SegredoCodigo, codigo, agora) is not null);
        if (colaborador is null)
            return Falha(ErroConsumo.CodigoExpirado,
                origem == OrigemConsumo.QrCode
                    ? "QR code expirado. Peça para o colaborador abrir o app de novo."
                    : "Código incorreto ou expirado. Confira a matrícula e o código que aparece no app.");

        var empresa = colaborador.Empresa!;
        var identificado = new ColaboradorIdentificado(colaborador.Id, colaborador.Nome, colaborador.Matricula,
            colaborador.Setor, colaborador.FotoUrl, empresa.Nome);

        if (!colaborador.Ativo || !empresa.Ativa)
            return Falha(ErroConsumo.ColaboradorInativo, "Colaborador sem direito ao benefício (inativo).", identificado);

        var convenios = await db.Convenios
            .Where(v => v.EmpresaId == empresa.Id && v.RestauranteId == restauranteId)
            .ToListAsync(ct);
        var convenio = convenios.FirstOrDefault(v => v.Presencial && v.VigenteEm(hoje));
        if (convenio is null)
            return Falha(ErroConsumo.SemConvenio, await MotivoSemConvenioAsync(convenios, empresa.Nome, restauranteId, hoje, ct), identificado);

        var usoAnterior = await UsoDoDiaAsync(colaborador.Id, hoje, ct);
        if (usoAnterior is not null)
            return JaUsou(identificado, usoAnterior);

        var consumo = new Consumo
        {
            EmpresaId = empresa.Id,
            RestauranteId = restauranteId,
            ColaboradorId = colaborador.Id,
            ConvenioId = convenio.Id,
            RegistradoEm = agora,
            Data = hoje,
            ValorSubsidio = empresa.ValorSubsidio,
            ValorCobradoColaborador = Regras.CobrancaDoColaborador(empresa, empresa.ValorSubsidio),
            Origem = origem,
            RegistradoPorId = usuarioId,
        };
        db.Consumos.Add(consumo);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Duas leituras ao mesmo tempo: o índice único do banco deixou passar só uma.
            db.Entry(consumo).State = EntityState.Detached;
            var uso = await UsoDoDiaAsync(colaborador.Id, hoje, ct);
            return JaUsou(identificado, uso);
        }

        return new ResultadoConsumo(true, null,
            $"Liberado. A empresa paga até {empresa.ValorSubsidio.ToString("C", Regras.PtBr)}; acima disso, cobre a diferença do colaborador.",
            identificado, consumo.Id, empresa.ValorSubsidio);
    }

    private Task<Consumo?> UsoDoDiaAsync(Guid colaboradorId, DateOnly dia, CancellationToken ct) =>
        db.Consumos.Include(c => c.Restaurante)
            .FirstOrDefaultAsync(c => c.ColaboradorId == colaboradorId && c.Data == dia && c.Status != StatusConsumo.Cancelado && c.ParaTerceiro == null, ct);

    private static ResultadoConsumo JaUsou(ColaboradorIdentificado colaborador, Consumo? uso)
    {
        var onde = uso?.Restaurante?.Nome is { } nome ? $" em {nome}" : "";
        var hora = uso is null ? "" : $" às {TimeZoneInfo.ConvertTime(uso.RegistradoEm, Regras.FusoBrasilia):HH:mm}";
        return new ResultadoConsumo(false, ErroConsumo.JaUsouHoje,
            $"O benefício de hoje já foi usado{onde}{hora}.", colaborador, null, 0, uso?.RegistradoEm);
    }

    /// <summary>Explica ao caixa por que o convênio não vale: outro restaurante, só entrega, ainda não começou ou encerrado.</summary>
    private async Task<string> MotivoSemConvenioAsync(List<Convenio> convenios, string empresa, Guid restauranteId, DateOnly hoje, CancellationToken ct)
    {
        var restaurante = await db.Restaurantes.Where(r => r.Id == restauranteId).Select(r => r.Nome).FirstOrDefaultAsync(ct) ?? "Este restaurante";
        var vigentes = convenios.Where(v => v.VigenteEm(hoje)).ToList();
        if (vigentes.Count > 0)
            return $"O convênio de {restaurante} com {empresa} é só para entrega, não para comer no local.";
        if (convenios.Where(v => v.Ativo && v.Inicio > hoje).MinBy(v => v.Inicio) is { } futuro)
            return $"O convênio de {restaurante} com {empresa} começa em {futuro.Inicio:dd/MM/yyyy}.";
        if (convenios.Count > 0)
            return $"O convênio de {restaurante} com {empresa} está encerrado.";
        return $"{restaurante} não tem convênio com {empresa}. Confira se o caixa entrou com o login deste restaurante.";
    }

    private static ResultadoConsumo Falha(ErroConsumo erro, string mensagem, ColaboradorIdentificado? colaborador = null) =>
        new(false, erro, mensagem, colaborador, null, 0);

    /// <summary>O restaurante cancela um registro feito por engano (só no mesmo dia e fora de fechamento).</summary>
    public async Task<bool> CancelarAsync(Guid restauranteId, Guid consumoId, CancellationToken ct = default)
    {
        var hoje = Regras.DataEmBrasilia(relogio.GetUtcNow());
        var consumo = await db.Consumos.FirstOrDefaultAsync(c => c.Id == consumoId && c.RestauranteId == restauranteId, ct);
        if (consumo is null || consumo.Data != hoje || consumo.FechamentoId is not null || consumo.Status == StatusConsumo.Cancelado
            || consumo.Origem == OrigemConsumo.Pedido) // pedido de entrega se cancela pelo pedido
            return false;
        consumo.Status = StatusConsumo.Cancelado;
        await db.SaveChangesAsync(ct);
        return true;
    }
}
