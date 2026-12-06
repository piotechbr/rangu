using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Shared;

namespace Rangu.Infrastructure;

public record ResultadoAcesso(Colaborador? Colaborador, string? Erro)
{
    public static ResultadoAcesso Falha(string erro) => new(null, erro);
}

/// <summary>Login, primeiro acesso e dados do colaborador para o app.</summary>
public class AcessoColaboradorService(RanguDbContext db, TimeProvider relogio)
{
    public const int TentativasAteBloquear = 5;
    public static readonly TimeSpan TempoBloqueio = TimeSpan.FromMinutes(15);

    private static readonly PasswordHasher<Colaborador> Hasher = new();
    private const string LoginInvalido = "Login ou senha incorretos.";

    public static string RotuloLogin(TipoLoginColaborador t) => t switch
    {
        TipoLoginColaborador.Cpf => "CPF",
        TipoLoginColaborador.Usuario => "Usuário",
        TipoLoginColaborador.Celular => "Celular",
        _ => "Matrícula",
    };

    public Task<Empresa?> EmpresaPorCodigoAsync(string codigo, CancellationToken ct = default)
    {
        var c = codigo.Trim().ToLowerInvariant();
        return db.Empresas.FirstOrDefaultAsync(e => e.Codigo == c && e.Ativa, ct);
    }

    private async Task<Colaborador?> BuscarAsync(Empresa empresa, string login, CancellationToken ct)
    {
        login = login.Trim();
        var q = db.Colaboradores.Include(c => c.Empresa).Where(c => c.EmpresaId == empresa.Id);
        return empresa.TipoLogin switch
        {
            TipoLoginColaborador.Cpf => await q.FirstOrDefaultAsync(c => c.Cpf == new string(login.Where(char.IsAsciiDigit).ToArray()), ct),
            TipoLoginColaborador.Usuario => await q.FirstOrDefaultAsync(c => c.Usuario == login.ToLower(), ct),
            TipoLoginColaborador.Celular => await q.FirstOrDefaultAsync(c => c.Matricula == Celular.Normalizar(login), ct),
            _ => await q.FirstOrDefaultAsync(c => c.Matricula == login, ct),
        };
    }

    public async Task<ResultadoAcesso> EntrarAsync(PedidoEntrar p, CancellationToken ct = default)
    {
        var empresa = await EmpresaPorCodigoAsync(p.Empresa, ct);
        if (empresa is null) return ResultadoAcesso.Falha("Empresa não encontrada. Confira o código da empresa.");

        var c = await BuscarAsync(empresa, p.Login, ct);
        if (c is null || !c.Ativo) return ResultadoAcesso.Falha(LoginInvalido);
        if (Bloqueado(c) is { } msg) return ResultadoAcesso.Falha(msg);
        if (c.SenhaHash is null)
            return ResultadoAcesso.Falha(empresa.ClienteDireto
                ? "Você ainda não criou sua senha. Toque em \"Primeiro acesso\" e use o código que o restaurante passou."
                : "Você ainda não criou sua senha. Toque em \"Primeiro acesso\" e use o código entregue pelo RH.");

        var r = Hasher.VerifyHashedPassword(c, c.SenhaHash, p.Senha);
        if (r == PasswordVerificationResult.Failed)
        {
            await RegistrarFalhaAsync(c, ct);
            return ResultadoAcesso.Falha(LoginInvalido);
        }
        if (r == PasswordVerificationResult.SuccessRehashNeeded) c.SenhaHash = Hasher.HashPassword(c, p.Senha);
        c.FalhasLogin = 0;
        c.BloqueadoAte = null;
        await db.SaveChangesAsync(ct);
        return new ResultadoAcesso(c, null);
    }

    public async Task<ResultadoAcesso> AtivarAsync(PedidoAtivar p, CancellationToken ct = default)
    {
        if (p.NovaSenha.Length < Senhas.TamanhoMinimo)
            return ResultadoAcesso.Falha($"A senha precisa ter pelo menos {Senhas.TamanhoMinimo} caracteres.");

        var empresa = await EmpresaPorCodigoAsync(p.Empresa, ct);
        if (empresa is null) return ResultadoAcesso.Falha("Empresa não encontrada. Confira o código da empresa.");

        const string invalido = "Dados não conferem. Confira o login e o código de ativação entregue pelo RH.";
        var c = await BuscarAsync(empresa, p.Login, ct);
        if (c is null || !c.Ativo) return ResultadoAcesso.Falha(invalido);
        if (Bloqueado(c) is { } msg) return ResultadoAcesso.Falha(msg);
        if (c.CodigoAtivacao is null)
            return ResultadoAcesso.Falha("Este acesso já foi ativado. Entre com sua senha ou peça ao RH um novo código.");

        var informado = Encoding.ASCII.GetBytes(p.CodigoAtivacao.Trim().ToUpperInvariant());
        if (!CryptographicOperations.FixedTimeEquals(informado, Encoding.ASCII.GetBytes(c.CodigoAtivacao)))
        {
            await RegistrarFalhaAsync(c, ct);
            return ResultadoAcesso.Falha(invalido);
        }

        c.SenhaHash = Hasher.HashPassword(c, p.NovaSenha);
        c.CodigoAtivacao = null;
        c.FalhasLogin = 0;
        c.BloqueadoAte = null;
        await db.SaveChangesAsync(ct);
        return new ResultadoAcesso(c, null);
    }

    /// <summary>
    /// Autocadastro do cliente pelo link do restaurante cliente direto: nome, celular, local de entrega e senha.
    /// O restaurante vê o cliente no portal e pode bloquear.
    /// </summary>
    public async Task<ResultadoAcesso> CadastrarAsync(PedidoCadastro p, CancellationToken ct = default)
    {
        var empresa = await EmpresaPorCodigoAsync(p.Empresa, ct);
        if (empresa is not { ClienteDireto: true }) return ResultadoAcesso.Falha("Este restaurante não aceita cadastro pelo app.");
        var nome = string.Join(' ', (p.Nome ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (nome.Length < 3) return ResultadoAcesso.Falha("Informe o seu nome.");
        if (nome.Length > 120) return ResultadoAcesso.Falha("O nome pode ter até 120 letras.");
        var celular = Celular.Normalizar(p.Celular);
        if (celular == "") return ResultadoAcesso.Falha("Celular inválido: use DDD + número, ex.: (11) 98765-4321.");
        if ((p.Senha ?? "").Length < Senhas.TamanhoMinimo)
            return ResultadoAcesso.Falha($"A senha precisa ter pelo menos {Senhas.TamanhoMinimo} caracteres.");
        if (!await db.Filiais.AnyAsync(f => f.Id == p.LocalId && f.EmpresaId == empresa.Id && f.Ativa, ct))
            return ResultadoAcesso.Falha("Escolha onde você quer receber.");
        if (await db.Colaboradores.AnyAsync(c => c.EmpresaId == empresa.Id && c.Matricula == celular, ct))
            return ResultadoAcesso.Falha("Este celular já tem cadastro. Entre com a sua senha.");

        var c = new Colaborador { EmpresaId = empresa.Id, FilialId = p.LocalId, Nome = nome, Matricula = celular, CodigoAtivacao = null, Empresa = empresa };
        c.SenhaHash = Hasher.HashPassword(c, p.Senha!);
        db.Colaboradores.Add(c);
        await db.SaveChangesAsync(ct);
        return new ResultadoAcesso(c, null);
    }

    public async Task<string?> TrocarSenhaAsync(Guid colaboradorId, PedidoTrocarSenha p, CancellationToken ct = default)
    {
        if (p.NovaSenha.Length < Senhas.TamanhoMinimo)
            return $"A nova senha precisa ter pelo menos {Senhas.TamanhoMinimo} caracteres.";
        var c = await db.Colaboradores.FindAsync([colaboradorId], ct);
        if (c?.SenhaHash is null) return "Colaborador não encontrado.";
        if (Hasher.VerifyHashedPassword(c, c.SenhaHash, p.SenhaAtual) == PasswordVerificationResult.Failed)
            return "A senha atual não confere.";
        c.SenhaHash = Hasher.HashPassword(c, p.NovaSenha);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<PerfilColaborador?> PerfilAsync(Guid colaboradorId, CancellationToken ct = default)
    {
        var c = await db.Colaboradores.Include(x => x.Empresa).Include(x => x.Filial).FirstOrDefaultAsync(x => x.Id == colaboradorId, ct);
        if (c is null || !c.Ativo || c.Empresa is not { Ativa: true } e) return null;
        return new PerfilColaborador(c.Id, c.Nome, e.ClienteDireto ? Celular.Formatar(c.Matricula) : c.Matricula, c.Setor, c.FotoUrl, e.Nome, e.Codigo, e.ValorSubsidio,
            Convert.ToBase64String(c.SegredoCodigo), relogio.GetUtcNow(), e.ClienteDireto, c.Filial?.Nome);
    }

    public async Task<Historico> HistoricoAsync(Guid colaboradorId, int ano, int mes, CancellationToken ct = default)
    {
        var inicio = new DateOnly(ano, mes, 1);
        var fim = inicio.AddMonths(1);
        var itens = await db.Consumos
            .Where(c => c.ColaboradorId == colaboradorId && c.Data >= inicio && c.Data < fim)
            .OrderByDescending(c => c.RegistradoEm)
            .Select(c => new
            {
                c.RegistradoEm, c.Restaurante!.Nome, c.ValorSubsidio, c.ValorCobradoColaborador, c.Status, c.ParaTerceiro,
                // Pedido de entrega: o prato (e a descrição, no pedido especial) aparecem no histórico.
                Pedido = db.Pedidos.Where(p => p.ConsumoId == c.Id).Select(p => new { p.NomePrato, p.Especial, p.Observacao, p.ValorAPagar }).FirstOrDefault(),
            })
            .ToListAsync(ct);

        var lista = itens.Select(i => new ItemHistorico(i.RegistradoEm, i.Nome, i.ValorSubsidio,
            i.Status == StatusConsumo.Valido ? i.ValorCobradoColaborador : 0,
            i.Status switch { StatusConsumo.Cancelado => "Cancelado", StatusConsumo.Contestado => "Em análise", _ => "Registrado" }, i.ParaTerceiro,
            i.Pedido is null ? null : i.Pedido.Especial ? $"Entrega · {i.Pedido.NomePrato}: {i.Pedido.Observacao}" : $"Entrega · {i.Pedido.NomePrato}",
            i.Pedido?.ValorAPagar ?? 0)).ToList();
        var validos = itens.Where(i => i.Status == StatusConsumo.Valido).ToList();
        return new Historico(ano, mes, lista, validos.Sum(i => i.ValorSubsidio), validos.Sum(i => i.ValorCobradoColaborador),
            validos.Sum(i => i.Pedido?.ValorAPagar ?? 0));
    }

    private string? Bloqueado(Colaborador c) =>
        c.BloqueadoAte is { } ate && ate > relogio.GetUtcNow()
            ? $"Muitas tentativas erradas. Tente de novo depois das {TimeZoneInfo.ConvertTime(ate, Regras.FusoBrasilia):HH:mm}."
            : null;

    private async Task RegistrarFalhaAsync(Colaborador c, CancellationToken ct)
    {
        c.FalhasLogin++;
        if (c.FalhasLogin >= TentativasAteBloquear)
        {
            c.BloqueadoAte = relogio.GetUtcNow().Add(TempoBloqueio);
            c.FalhasLogin = 0;
        }
        await db.SaveChangesAsync(ct);
    }
}
