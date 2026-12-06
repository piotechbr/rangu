namespace Rangu.Shared;

// Contratos entre o app do colaborador (Rangu.App) e a API (Rangu.Api).

public record EmpresaPublica(string Codigo, string Nome, string TipoLogin, string RotuloLogin,
    // Restaurante cliente direto: a pessoa pode criar a conta sozinha, escolhendo o local de entrega.
    bool ClienteDireto = false, List<LocalEntrega>? Locais = null);

public record LocalEntrega(Guid Id, string Nome);

/// <summary>Autocadastro do cliente de um restaurante cliente direto.</summary>
public record PedidoCadastro(string Empresa, string Nome, string Celular, Guid LocalId, string Senha);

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
    // Segredo do código de 1 minuto, em base64. Permite mostrar o QR sem internet.
    string Segredo,
    // Hora do servidor, para o app corrigir o relógio do celular se estiver adiantado/atrasado.
    DateTimeOffset AgoraServidor,
    // Cliente de restaurante cliente direto: sem QR nem subsídio, só pedidos pelo app, pagos na entrega.
    bool ClienteDireto = false,
    // Onde recebe as entregas (filial ou local de entrega).
    string? LocalEntrega = null);

public record RespostaEntrar(string Token, PerfilColaborador Perfil);

// ParaTerceiro: refeição pedida para outra pessoa (não desconta na folha).
public record ItemHistorico(DateTimeOffset Quando, string Restaurante, decimal ValorSubsidio, decimal ValorDescontar, string Status, string? ParaTerceiro = null, string? Pedido = null,
    // O que a pessoa pagou (ou paga) ao restaurante na entrega.
    decimal ValorNaEntrega = 0);

public record Historico(int Ano, int Mes, List<ItemHistorico> Itens, decimal TotalSubsidio, decimal TotalDescontar, decimal TotalNaEntrega = 0);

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
    // "Campinas/SP"
    string Cidade,
    // Se o convênio atende a filial do colaborador (aparece primeiro e é o único que entrega para ele).
    bool DaMinhaFilial,
    bool Presencial,
    bool Delivery,
    // Horário limite para pedir e cancelar a entrega ("10:30"). Vazio = o restaurante não recebe pedidos.
    string? PedidosAte,
    // Até que horas dá para cancelar o pedido.
    string? CancelarAte,
    // Horário da entrega ("12:00").
    string? EntregaAs,
    // Se dá para pedir entrega agora (convênio com entrega e antes do horário limite).
    bool AceitaPedidoAgora,
    // O restaurante já recebeu o máximo de pedidos que aceita hoje.
    bool LimiteAtingido,
    // Se dá para pedir também para outra pessoa (consultor, visitante).
    bool AceitaTerceiros,
    // Se aceita "Pedido especial" (o colaborador descreve o que quer).
    bool AceitaPedidoEspecial,
    List<PratoDoCardapio> CardapioHoje,
    // Número do WhatsApp do restaurante (cadastrado, ou o telefone se for celular). Vazio = sem WhatsApp.
    string? WhatsApp = null);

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

// ParaTerceiro: nome (ou empresa) da pessoa, quando o pedido é para outra pessoa.
// Pedido especial: PratoId vazio, RestauranteId preenchido e a descrição do pedido em Observacao.
public record PedidoNovo(Guid? PratoId, string? Observacao, string? ParaTerceiro = null, Guid? RestauranteId = null);

/// <summary>O pedido de entrega de hoje do colaborador.</summary>
public record MeuPedido(
    Guid Id,
    string Restaurante,
    string Prato,
    List<string> Itens,
    string? Observacao,
    // Onde será entregue (filial ou empresa).
    string Local,
    string? EntregaAs,
    string? PedidosAte,
    // Até que horas dá para cancelar.
    string? CancelarAte,
    // Quanto o colaborador paga na entrega (zero se o prato cabe no benefício).
    decimal ValorAPagar,
    bool PodeCancelar,
    // Para quem é, quando o pedido é para outra pessoa. Vazio = para o próprio colaborador.
    string? ParaTerceiro,
    DateTimeOffset CriadoEm,
    // WhatsApp do restaurante, para falar sobre o pedido.
    string? WhatsApp = null,
    // Já passou o horário de entrega: dá para avisar que não chegou.
    bool PodeAvisarNaoRecebido = false,
    // Quando o colaborador avisou que não recebeu.
    DateTimeOffset? NaoRecebidoEm = null);
