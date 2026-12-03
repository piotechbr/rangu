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

    public static DateOnly Competencia(DateOnly data) => new(data.Year, data.Month, 1);
}
