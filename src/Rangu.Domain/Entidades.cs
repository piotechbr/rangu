namespace Rangu.Domain;

public class Empresa
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Nome { get; set; }
    public required string Cnpj { get; set; }

    /// <summary>Código curto que o colaborador digita no app (ou vem no link) para achar a empresa. Ex.: "metalurgica".</summary>
    public required string Codigo { get; set; }

    public TipoLoginColaborador TipoLogin { get; set; } = TipoLoginColaborador.Matricula;

    /// <summary>Quanto a empresa cobre por refeição. Acima disso o colaborador paga a diferença ao restaurante, na hora.</summary>
    public decimal ValorSubsidio { get; set; }

    public TipoCobrancaColaborador CobrancaColaborador { get; set; } = TipoCobrancaColaborador.Nenhuma;

    /// <summary>Valor em reais (ValorFixo) ou percentual 0–100 (Percentual).</summary>
    public decimal ValorCobranca { get; set; }

    public bool Ativa { get; set; } = true;

    /// <summary>
    /// Carteira de clientes de um restaurante cliente direto (vende só pelo app, sem convênio com empresa).
    /// Os clientes são os "colaboradores" desta empresa, as filiais são os locais de entrega e não há subsídio.
    /// </summary>
    public Guid? RestauranteProprioId { get; set; }
    public bool ClienteDireto => RestauranteProprioId is not null;

    public List<Filial> Filiais { get; set; } = [];
}

public class Filial
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public required string Nome { get; set; }
    public string? Endereco { get; set; }
    public string Cidade { get; set; } = "";
    /// <summary>Sigla do estado (SP, RJ...).</summary>
    public string? Uf { get; set; }

    public string CidadeUf => Regras.CidadeUf(Cidade, Uf);
    public bool Ativa { get; set; } = true;
}

public class Colaborador
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public Guid? FilialId { get; set; }
    public Filial? Filial { get; set; }

    public required string Nome { get; set; }
    public required string Matricula { get; set; }
    public string? Cpf { get; set; }
    public string? Usuario { get; set; }
    public string? Setor { get; set; }
    public string? Email { get; set; }
    public string? FotoUrl { get; set; }

    public string? SenhaHash { get; set; }

    /// <summary>Entregue pelo RH para o primeiro acesso (criar a senha). Some depois de usado.</summary>
    public string? CodigoAtivacao { get; set; } = NovoCodigoAtivacao();

    public int FalhasLogin { get; set; }
    public DateTimeOffset? BloqueadoAte { get; set; }

    /// <summary>8 caracteres sem os que se confundem (0/O, 1/I/L).</summary>
    public static string NovoCodigoAtivacao()
    {
        const string alfabeto = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        return string.Create(8, 0, (s, _) =>
        {
            for (var i = 0; i < s.Length; i++) s[i] = alfabeto[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alfabeto.Length)];
        });
    }

    /// <summary>Segredo do código que muda a cada minuto (QR e 6 dígitos). Fica também no celular do colaborador.</summary>
    public byte[] SegredoCodigo { get; set; } = CodigoTemporario.NovoSegredo();

    public bool Ativo { get; set; } = true;
}

public class Restaurante
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Nome { get; set; }
    public required string Cnpj { get; set; }
    public string? Endereco { get; set; }
    public string? Telefone { get; set; }
    /// <summary>Número do WhatsApp para o colaborador mandar mensagem. Vazio = usa o telefone, se for celular.</summary>
    public string? WhatsApp { get; set; }
    public string Cidade { get; set; } = "";
    public string? Uf { get; set; }
    /// <summary>Empresa que cadastrou o restaurante (o RH dela pode gerenciar os acessos do caixa). Vazio = cadastrado pela administração.</summary>
    public Guid? CriadoPorEmpresaId { get; set; }

    public string CidadeUf => Regras.CidadeUf(Cidade, Uf);
    public bool Ativo { get; set; } = true;

    /// <summary>Até que horas do dia o colaborador pode pedir a entrega. Vazio = não recebe pedidos.</summary>
    public TimeOnly? PedidosAte { get; set; }
    /// <summary>Até que horas o colaborador pode cancelar. Vazio = o mesmo horário dos pedidos.</summary>
    public TimeOnly? CancelamentosAte { get; set; }

    public TimeOnly? LimiteCancelamento => CancelamentosAte ?? PedidosAte;
    /// <summary>Horário em que o restaurante entrega (informativo para o colaborador).</summary>
    public TimeOnly? EntregaAs { get; set; }
    /// <summary>Quantos pedidos de entrega o restaurante aceita por dia (todas as empresas). Vazio = sem limite.</summary>
    public int? LimitePedidosDia { get; set; }
    /// <summary>Se o colaborador pode pedir também para outra pessoa (consultor, visitante), identificada pelo nome.</summary>
    public bool AceitaTerceiros { get; set; }
    /// <summary>Se aceita "Pedido especial": o colaborador descreve o que quer (só carne, sem carne...) em vez de escolher um prato.</summary>
    public bool AceitaPedidoEspecial { get; set; }
}

/// <summary>Contrato entre uma empresa e um restaurante credenciado.</summary>
public class Convenio
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public Guid RestauranteId { get; set; }
    public Restaurante? Restaurante { get; set; }

    public bool Presencial { get; set; } = true;
    public bool Delivery { get; set; }
    public PagadorPlataforma PagadorPlataforma { get; set; } = PagadorPlataforma.Empresa;

    public DateOnly Inicio { get; set; }
    public DateOnly? Fim { get; set; }
    public bool Ativo { get; set; } = true;

    public bool VigenteEm(DateOnly data) => Ativo && data >= Inicio && (Fim is null || data <= Fim);

    /// <summary>Filiais atendidas. Vazio = a empresa toda.</summary>
    public List<ConvenioFilial> Filiais { get; set; } = [];

    /// <summary>Se o convênio é da filial (ou da empresa toda). Só vale para entrega: no local, qualquer colaborador usa.</summary>
    public bool AtendeFilial(Guid? filialId) => Filiais.Count == 0 || (filialId is { } f && Filiais.Any(x => x.FilialId == f));
}

/// <summary>Uso do subsídio: o que antes era a assinatura no caderno do restaurante.</summary>
public class Consumo
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmpresaId { get; set; }
    public Guid RestauranteId { get; set; }
    public Restaurante? Restaurante { get; set; }
    public Guid ColaboradorId { get; set; }
    public Colaborador? Colaborador { get; set; }
    public Guid ConvenioId { get; set; }

    public DateTimeOffset RegistradoEm { get; set; }

    /// <summary>Dia do consumo no horário de Brasília. Base da regra de um uso por dia.</summary>
    public DateOnly Data { get; set; }

    /// <summary>Valor do subsídio que o restaurante vai cobrar da empresa (fixado no momento do uso).</summary>
    public decimal ValorSubsidio { get; set; }

    /// <summary>Quanto a empresa vai descontar do colaborador na folha (fixado no momento do uso).</summary>
    public decimal ValorCobradoColaborador { get; set; }

    public OrigemConsumo Origem { get; set; }
    public StatusConsumo Status { get; set; } = StatusConsumo.Valido;
    public string? MotivoContestacao { get; set; }

    /// <summary>Usuário do portal do restaurante que leu o QR.</summary>
    public Guid RegistradoPorId { get; set; }

    /// <summary>Refeição pedida pelo colaborador para outra pessoa (nome ou empresa). A empresa paga como convidado: não desconta na folha.</summary>
    public string? ParaTerceiro { get; set; }

    public Guid? FechamentoId { get; set; }
}

/// <summary>Fechamento mensal de uma empresa com um restaurante.</summary>
public class Fechamento
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EmpresaId { get; set; }
    public Empresa? Empresa { get; set; }
    public Guid RestauranteId { get; set; }
    public Restaurante? Restaurante { get; set; }

    /// <summary>Primeiro dia do mês de competência.</summary>
    public DateOnly Competencia { get; set; }

    public int Quantidade { get; set; }
    public decimal Total { get; set; }
    public StatusFechamento Status { get; set; } = StatusFechamento.Aberto;

    public DateTimeOffset GeradoEm { get; set; }
    public DateTimeOffset? AprovadoEm { get; set; }
    public DateTimeOffset? PagoEm { get; set; }
    /// <summary>Dia em que a empresa pagou o restaurante (informado por ela).</summary>
    public DateOnly? DataPagamento { get; set; }
    /// <summary>Referência do pagamento: id do Pix, número do boleto, observação.</summary>
    public string? Comprovante { get; set; }
    public const int TamanhoComprovante = 200;

    public List<Consumo> Consumos { get; set; } = [];
}

/// <summary>Filial (cidade) atendida por um convênio.</summary>
public class ConvenioFilial
{
    public Guid ConvenioId { get; set; }
    public Guid FilialId { get; set; }
    public Filial? Filial { get; set; }
}
