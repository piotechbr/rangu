namespace Rangu.Shared;

/// <summary>Número de celular brasileiro: login dos clientes de restaurante cliente direto.</summary>
public static class Celular
{
    /// <summary>Só os dígitos, com DDD e sem o 55. Vazio se não parece um celular (DDD + 9 + 8 dígitos).</summary>
    public static string Normalizar(string? numero)
    {
        var d = numero is null ? "" : new string(numero.Where(char.IsAsciiDigit).ToArray());
        if (d.Length == 13 && d.StartsWith("55")) d = d[2..];
        return d.Length == 11 && d[2] == '9' ? d : "";
    }

    public static bool Valido(string? numero) => Normalizar(numero) != "";

    /// <summary>(11) 98765-4321</summary>
    public static string Formatar(string? numero) =>
        Normalizar(numero) is { Length: 11 } d ? $"({d[..2]}) {d[2..7]}-{d[7..]}" : numero ?? "";
}
