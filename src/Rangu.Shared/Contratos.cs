namespace Rangu.Shared;

// Contratos entre o app do colaborador (Rangu.App) e a API (Rangu.Api).

public record EmpresaPublica(string Codigo, string Nome, string TipoLogin, string RotuloLogin);

public record PedidoEntrar(string Empresa, string Login, string Senha);

public record PedidoAtivar(string Empresa, string Login, string CodigoAtivacao, string NovaSenha);

public record PedidoTrocarSenha(string SenhaAtual, string NovaSenha);

public record PerfilColaborador(
    Guid Id,
    string Nome,
    string Matricula,
    string? Setor,
    string? FotoUrl,
    string Empresa,
    string EmpresaCodigo,
    decimal ValorSubsidio,
    /// <summary>Segredo do código de 1 minuto, em base64. Permite mostrar o QR sem internet.</summary>
    string Segredo,
    /// <summary>Hora do servidor, para o app corrigir o relógio do celular se estiver adiantado/atrasado.</summary>
    DateTimeOffset AgoraServidor);

public record RespostaEntrar(string Token, PerfilColaborador Perfil);

public record ItemHistorico(DateTimeOffset Quando, string Restaurante, decimal ValorSubsidio, decimal ValorDescontar, string Status);

public record Historico(int Ano, int Mes, List<ItemHistorico> Itens, decimal TotalSubsidio, decimal TotalDescontar);

public record Problema(string Mensagem);

public static class Senhas
{
    public const int TamanhoMinimo = 6;
}

/// <summary>Restaurante onde o colaborador pode usar o benefício, com o cardápio do dia.</summary>
public record RestauranteConveniado(
    Guid Id,
    string Nome,
    string? Endereco,
    string? Telefone,
    bool Presencial,
    bool Delivery,
    List<PratoDoCardapio> CardapioHoje);

/// <summary>Prato no cardápio do dia. Fotos são endereços relativos ao app (imagens/{id}).</summary>
public record PratoDoCardapio(
    Guid Id,
    string Nome,
    string? Descricao,
    List<string> Itens,
    decimal? Preco,
    string? Miniatura,
    string? Foto,
    bool Esgotado);
