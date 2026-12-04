namespace Rangu.Domain;

/// <summary>Em que dias o prato aparece no cardápio.</summary>
public enum DisponibilidadePrato
{
    /// <summary>Prato fixo: aparece todos os dias.</summary>
    TodosOsDias = 1,
    /// <summary>Aparece em dias da semana escolhidos (ex.: feijoada às quartas).</summary>
    DiasDaSemana = 2,
    /// <summary>Prato do dia: o restaurante escolhe as datas na tela do cardápio.</summary>
    DatasEscolhidas = 3,
}

/// <summary>Prato pronto ou marmita oferecida pelo restaurante.</summary>
public class Prato
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid RestauranteId { get; set; }
    public Restaurante? Restaurante { get; set; }

    public required string Nome { get; set; }
    public string? Descricao { get; set; }
    /// <summary>O que vem no prato/marmita, na ordem em que o restaurante escreveu.</summary>
    public List<string> Itens { get; set; } = [];
    /// <summary>Vazio quando o prato sai pelo valor do benefício.</summary>
    public decimal? Preco { get; set; }

    public DisponibilidadePrato Disponibilidade { get; set; } = DisponibilidadePrato.TodosOsDias;
    /// <summary>Dias da semana, um bit por dia: 1 &lt;&lt; (int)DayOfWeek (domingo = 1, segunda = 2...).</summary>
    public int DiasSemana { get; set; }

    public Guid? ImagemId { get; set; }
    /// <summary>Desligado = arquivado: some do cardápio mas fica no histórico.</summary>
    public bool Ativo { get; set; } = true;
    public DateTimeOffset CriadoEm { get; set; } = DateTimeOffset.UtcNow;

    public static int Bit(DayOfWeek dia) => 1 << (int)dia;

    public bool ServeNoDiaDaSemana(DayOfWeek dia) => (DiasSemana & Bit(dia)) != 0;

    /// <summary>Se o prato aparece na data. <paramref name="escolhidoNaData"/> vale só para o prato do dia.</summary>
    public bool ApareceEm(DateOnly data, bool escolhidoNaData) => Ativo && Disponibilidade switch
    {
        DisponibilidadePrato.TodosOsDias => true,
        DisponibilidadePrato.DiasDaSemana => ServeNoDiaDaSemana(data.DayOfWeek),
        DisponibilidadePrato.DatasEscolhidas => escolhidoNaData,
        _ => false,
    };
}

/// <summary>
/// Marcação de um prato em uma data: para o prato do dia, a presença da linha quer dizer "está no cardápio";
/// para qualquer prato, <see cref="Esgotado"/> tira da venda só naquele dia.
/// </summary>
public class PratoNaData
{
    public Guid PratoId { get; set; }
    public DateOnly Data { get; set; }
    public bool Esgotado { get; set; }
}

/// <summary>Foto guardada no banco (o disco do servidor é apagado a cada publicação). Sempre JPEG.</summary>
public class Imagem
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required byte[] Conteudo { get; set; }
    /// <summary>Versão pequena para listas e para o app (economiza dados no celular).</summary>
    public required byte[] Miniatura { get; set; }
    public DateTimeOffset CriadaEm { get; set; } = DateTimeOffset.UtcNow;
}
