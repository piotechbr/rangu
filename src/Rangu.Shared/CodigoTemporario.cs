using System.Security.Cryptography;

namespace Rangu.Shared;

/// <summary>
/// Código de 6 dígitos que muda a cada minuto (TOTP, RFC 6238, HMAC-SHA1).
/// O app do colaborador gera o código com o segredo dele, mesmo sem internet.
/// O mesmo código vai no QR e aparece em texto para ser digitado se a câmera falhar.
/// </summary>
public static class CodigoTemporario
{
    public const int PassoSegundos = 60;
    public const int Digitos = 6;

    /// <summary>Aceita o passo anterior e o seguinte, para tolerar relógios um pouco fora de hora.</summary>
    public const int Tolerancia = 1;

    public static byte[] NovoSegredo() => RandomNumberGenerator.GetBytes(20);

    public static long Passo(DateTimeOffset instante) => instante.ToUnixTimeSeconds() / PassoSegundos;

    public static string Gerar(byte[] segredo, DateTimeOffset instante) => GerarNoPasso(segredo, Passo(instante));

    /// <summary>Valida o código e devolve o passo em que ele foi gerado (para impedir reuso), ou null.</summary>
    public static long? Validar(byte[] segredo, string codigo, DateTimeOffset instante)
    {
        if (codigo is not { Length: Digitos } || !codigo.All(char.IsAsciiDigit))
            return null;

        var atual = Passo(instante);
        for (var p = atual - Tolerancia; p <= atual + Tolerancia; p++)
        {
            var esperado = GerarNoPasso(segredo, p);
            if (CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.ASCII.GetBytes(esperado),
                    System.Text.Encoding.ASCII.GetBytes(codigo)))
                return p;
        }
        return null;
    }

    private static string GerarNoPasso(byte[] segredo, long passo)
    {
        Span<byte> contador = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(contador, passo);

        Span<byte> hash = stackalloc byte[20];
        HMACSHA1.HashData(segredo, contador, hash);

        var offset = hash[^1] & 0x0F;
        var binario = ((hash[offset] & 0x7F) << 24)
                      | (hash[offset + 1] << 16)
                      | (hash[offset + 2] << 8)
                      | hash[offset + 3];

        return (binario % 1_000_000).ToString("D6");
    }

    /// <summary>Conteúdo do QR: "RANGU1:{colaboradorId sem traços}:{código}".</summary>
    public static string ConteudoQr(Guid colaboradorId, string codigo) => $"RANGU1:{colaboradorId:N}:{codigo}";

    public static bool TentarLerQr(string conteudo, out Guid colaboradorId, out string codigo)
    {
        colaboradorId = Guid.Empty;
        codigo = "";
        var partes = conteudo.Trim().Split(':');
        if (partes is not ["RANGU1", var id, var c] || !Guid.TryParseExact(id, "N", out colaboradorId))
            return false;
        codigo = c;
        return true;
    }
}
