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

    /// <summary>Se o prato aparece na data pela regra do cadastro (sem os ajustes do dia).</summary>
    public bool ApareceNaRegra(DateOnly data) => Disponibilidade switch
    {
        DisponibilidadePrato.TodosOsDias => true,
        DisponibilidadePrato.DiasDaSemana => ServeNoDiaDaSemana(data.DayOfWeek),
        _ => false, // prato do dia: só quando o restaurante inclui
    };

    /// <summary>Se o prato aparece na data: a regra do cadastro, a menos que o restaurante tenha mudado aquele dia.</summary>
    public bool ApareceEm(DateOnly data, bool? incluidoNoDia) => Ativo && (incluidoNoDia ?? ApareceNaRegra(data));
}

/// <summary>
/// Ajuste do cardápio de um dia para um prato: <see cref="Incluido"/> põe (true) ou tira (false) o prato só naquele dia,
/// e <see cref="Esgotado"/> marca que acabou. Sem linha, vale a regra do cadastro do prato.
/// </summary>
public class PratoNaData
{
    public Guid PratoId { get; set; }
    public DateOnly Data { get; set; }
    /// <summary>Vazio = segue a regra do prato.</summary>
    public bool? Incluido { get; set; }
    public bool Esgotado { get; set; }

    public bool SemEfeito => Incluido is null && !Esgotado;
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
