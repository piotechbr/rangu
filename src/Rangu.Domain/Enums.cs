global using Rangu.Shared;
namespace Rangu.Domain;

/// <summary>Como o colaborador se identifica no login do app. Cada empresa escolhe a sua.</summary>
public enum TipoLoginColaborador
{
    Matricula = 1,
    Cpf = 2,
    Usuario = 3,
    /// <summary>Clientes de restaurante cliente direto: entram com o número do celular (guardado na matrícula, só dígitos).</summary>
    Celular = 4,
}

/// <summary>Quanto a empresa cobra do colaborador pelo subsídio usado (vai para o arquivo da folha).</summary>
public enum TipoCobrancaColaborador
{
    Nenhuma = 0,
    ValorFixo = 1,
    Percentual = 2,
}

/// <summary>Quem paga a plataforma no contrato entre a empresa e o restaurante.</summary>
public enum PagadorPlataforma
{
    Empresa = 1,
    Restaurante = 2,
}

public enum OrigemConsumo
{
    QrCode = 1,
    CodigoDigitado = 2,
    /// <summary>Pedido de entrega feito pelo app.</summary>
    Pedido = 3,
}

public enum StatusConsumo
{
    Valido = 1,
    Contestado = 2,
    Cancelado = 3,
}

public enum StatusFechamento
{
    Aberto = 1,
    EmRevisao = 2,
    Aprovado = 3,
    Pago = 4,
}

public enum PerfilUsuario
{
    AdminPlataforma = 1,
    Empresa = 2,
    Restaurante = 3,
}
