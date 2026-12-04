namespace Rangu.Domain;

public static class Regras
{
    public static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public static readonly TimeZoneInfo FusoBrasilia = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public static DateOnly DataEmBrasilia(DateTimeOffset instante) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instante, FusoBrasilia).DateTime);

    /// <summary>Quanto a empresa desconta do colaborador por um uso do subsídio.</summary>
    public static decimal CobrancaDoColaborador(Empresa empresa, decimal valorSubsidio) => empresa.CobrancaColaborador switch
    {
        TipoCobrancaColaborador.ValorFixo => Math.Min(empresa.ValorCobranca, valorSubsidio),
        TipoCobrancaColaborador.Percentual => Math.Round(valorSubsidio * Math.Clamp(empresa.ValorCobranca, 0, 100) / 100m, 2, MidpointRounding.AwayFromZero),
        _ => 0m,
    };

    public static TimeOnly HoraEmBrasilia(DateTimeOffset instante) =>
        TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(instante, FusoBrasilia).DateTime);

    public static string CidadeUf(string? cidade, string? uf) =>
        string.IsNullOrWhiteSpace(cidade) ? "" : string.IsNullOrWhiteSpace(uf) ? cidade.Trim() : $"{cidade.Trim()}/{uf.Trim().ToUpperInvariant()}";

    public static string Hora(TimeOnly? h) => h is { } v ? v.ToString("HH:mm") : "";

    public static DateOnly Competencia(DateOnly data) => new(data.Year, data.Month, 1);

    public static string SoDigitos(string? texto) => new((texto ?? "").Where(char.IsAsciiDigit).ToArray());

    /// <summary>Confere os dígitos verificadores do CPF.</summary>
    public static bool CpfValido(string? cpf)
    {
        var d = SoDigitos(cpf);
        if (d.Length != 11 || d.Distinct().Count() == 1) return false;
        for (var t = 9; t < 11; t++)
        {
            var soma = 0;
            for (var i = 0; i < t; i++) soma += (d[i] - '0') * (t + 1 - i);
            var dv = soma * 10 % 11 % 10;
            if (d[t] - '0' != dv) return false;
        }
        return true;
    }

    public static string FormatarCpf(string? cpf) =>
        SoDigitos(cpf) is { Length: 11 } d ? $"{d[..3]}.{d[3..6]}.{d[6..9]}-{d[9..]}" : cpf ?? "";

    public static string FormatarCnpj(string? cnpj) =>
        SoDigitos(cnpj) is { Length: 14 } d ? $"{d[..2]}.{d[2..5]}.{d[5..8]}/{d[8..12]}-{d[12..]}" : cnpj ?? "";
}
