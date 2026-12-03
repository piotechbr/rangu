using QRCoder;

namespace Rangu.Shared;

public static class Qr
{
    /// <summary>QR code em SVG (escala sozinho, nítido em qualquer tela).</summary>
    public static string Svg(string conteudo)
    {
        using var gerador = new QRCodeGenerator();
        using var dados = gerador.CreateQrCode(conteudo, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(dados).GetGraphic(8);
    }
}
