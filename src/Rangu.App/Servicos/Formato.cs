using System.Globalization;

namespace Rangu.App.Servicos;

/// <summary>Formatos brasileiros sem carregar os dados de cultura completos no navegador (economiza download).</summary>
public static class Formato
{
    private static readonly NumberFormatInfo Numeros = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };

    private static readonly string[] Meses =
        ["janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];

    private static readonly string[] DiasSemana = ["dom", "seg", "ter", "qua", "qui", "sex", "sáb"];

    public static string Reais(decimal v) => "R$ " + v.ToString("#,##0.00", Numeros);

    public static string Mes(int ano, int mes) => $"{Meses[mes - 1]} de {ano}";

    public static string DiaHora(DateTimeOffset quando)
    {
        var l = quando.ToLocalTime();
        return $"{DiasSemana[(int)l.DayOfWeek]}, {l:dd/MM} às {l:HH:mm}";
    }

    public static string PrimeiroNome(string nome) =>
        nome.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? nome;

    /// <summary>Bom dia, boa tarde ou boa noite pela hora do celular.</summary>
    public static string Saudacao() => DateTime.Now.Hour switch { < 12 => "Bom dia", < 18 => "Boa tarde", _ => "Boa noite" };

    public static string Iniciais(string nome)
    {
        var p = nome.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return p.Length switch
        {
            0 => "?",
            1 => p[0][..1].ToUpper(),
            _ => $"{char.ToUpper(p[0][0])}{char.ToUpper(p[^1][0])}",
        };
    }
}
