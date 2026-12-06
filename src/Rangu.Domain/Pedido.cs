namespace Rangu.Domain;

public enum StatusPedido
{
    Confirmado = 1,
    Cancelado = 2,
}

/// <summary>
/// Pedido de entrega feito pelo colaborador no app. Guarda uma cópia do prato (nome, itens, preço) e do local de
/// entrega, para a lista do restaurante não mudar se o cardápio for editado depois.
/// Conta como o uso do benefício do dia: cria um <see cref="Consumo"/> junto.
/// </summary>
public class Pedido
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public Guid RestauranteId { get; set; }
    public Restaurante? Restaurante { get; set; }
    public Guid ColaboradorId { get; set; }
    public Colaborador? Colaborador { get; set; }
    public Guid? FilialId { get; set; }

    /// <summary>Vazio no pedido especial (o colaborador descreve o que quer na observação).</summary>
    public Guid? PratoId { get; set; }
    public bool Especial { get; set; }
    public required string NomePrato { get; set; }
    public List<string> Itens { get; set; } = [];
    public decimal? Preco { get; set; }
    public string? Observacao { get; set; }
    /// <summary>Onde entregar: nome da filial do colaborador, ou da empresa.</summary>
    public required string LocalEntrega { get; set; }
    /// <summary>O que o colaborador paga ao restaurante na entrega (preço acima do benefício).</summary>
    public decimal ValorAPagar { get; set; }

    public DateOnly Data { get; set; }
    public DateTimeOffset CriadoEm { get; set; }
    public StatusPedido Status { get; set; } = StatusPedido.Confirmado;
    public DateTimeOffset? CanceladoEm { get; set; }
    /// <summary>Quando o colaborador avisou que a entrega não chegou. Vazio = não houve aviso.</summary>
    public DateTimeOffset? NaoRecebidoEm { get; set; }
    /// <summary>Quando o restaurante marcou que recebeu o valor a pagar na entrega. Vazio = não marcado.</summary>
    public DateTimeOffset? PagoEm { get; set; }

    /// <summary>Para quem é a marmita, quando o colaborador pede para outra pessoa. Vazio = para ele mesmo.</summary>
    public string? ParaTerceiro { get; set; }

    public Guid ConsumoId { get; set; }

    public const int TamanhoObservacao = 300;
    public const string NomeEspecial = "Pedido especial";
    public const int TamanhoTerceiro = 100;
}
