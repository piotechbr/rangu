namespace Rangu.Shared;

/// <summary>Número e link do WhatsApp do restaurante (usado pela API, pelo app e pelo portal).</summary>
public static class WhatsApp
{
    /// <summary>
    /// O número para conversar: o WhatsApp cadastrado ou, se vazio, o telefone quando ele é celular
    /// (11 dígitos com 9 depois do DDD). Devolve null quando não há número de WhatsApp.
    /// </summary>
    public static string? Numero(string? whatsApp, string? telefone)
    {
        if (!string.IsNullOrWhiteSpace(whatsApp)) return whatsApp.Trim();
        var d = Digitos(telefone);
        if (d.StartsWith("55") && d.Length == 13) d = d[2..];
        return d.Length == 11 && d[2] == '9' ? telefone!.Trim() : null;
    }

    /// <summary>Link wa.me com o código do Brasil, já com a mensagem escrita (opcional).</summary>
    public static string Link(string numero, string? mensagem = null)
    {
        var d = Digitos(numero);
        if (d.Length is 10 or 11) d = "55" + d;
        return $"https://wa.me/{d}" + (string.IsNullOrWhiteSpace(mensagem) ? "" : "?text=" + Uri.EscapeDataString(mensagem));
    }

    /// <summary>Se o número digitado parece um telefone válido para o WhatsApp (DDD + número, com ou sem 55).</summary>
    public static bool Valido(string? numero) => Digitos(numero).Length is 10 or 11 or 12 or 13;

    private static string Digitos(string? t) => t is null ? "" : new(t.Where(char.IsAsciiDigit).ToArray());
}
