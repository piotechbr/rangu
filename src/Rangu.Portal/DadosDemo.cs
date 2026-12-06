using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Infrastructure;

namespace Rangu.Portal;

/// <summary>Dados fictícios para desenvolvimento. Só roda em Development e só se o banco estiver vazio.</summary>
public static class DadosDemo
{
    public const string Senha = "Rangu@2026";

    public static async Task CriarAsync(IServiceProvider sp)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RanguDbContext>();
        await db.Database.MigrateAsync();
        if (!await db.Empresas.AnyAsync()) await CriarEmpresaDemoAsync(scope.ServiceProvider, db);
        await CriarSegundaEmpresaAsync(db);
        await CriarCardapioDemoAsync(db);
    }

    /// <summary>Endereço e alguns pratos no Restaurante Demo, para ver o cardápio no portal e no app.</summary>
    private static async Task CriarCardapioDemoAsync(RanguDbContext db)
    {
        var r = await db.Restaurantes.FirstAsync(x => x.Cnpj == "22222222000191");
        if (r.Cidade == "") { (r.Cidade, r.Uf) = ("São Paulo", "SP"); await db.SaveChangesAsync(); }
        if (await db.Pratos.AnyAsync(p => p.RestauranteId == r.Id)) return;
        r.Endereco ??= "Av. Paulista, 1000 - Bela Vista";
        r.Telefone ??= "(11) 3333-4444";
        var doDia = new Prato
        {
            RestauranteId = r.Id, Nome = "Bife à parmegiana", Disponibilidade = DisponibilidadePrato.DatasEscolhidas,
            Itens = ["Arroz", "Fritas", "Bife à parmegiana", "Salada"],
        };
        db.Pratos.AddRange(
            new Prato { RestauranteId = r.Id, Nome = "Marmita de frango grelhado", Itens = ["Arroz", "Feijão", "Frango grelhado", "Salada"] },
            new Prato { RestauranteId = r.Id, Nome = "Marmita fitness", Itens = ["Arroz integral", "Legumes", "Tilápia"], Preco = 29.90m },
            new Prato
            {
                RestauranteId = r.Id, Nome = "Feijoada", Disponibilidade = DisponibilidadePrato.DiasDaSemana,
                DiasSemana = Prato.Bit(DayOfWeek.Wednesday) | Prato.Bit(DayOfWeek.Saturday),
                Itens = ["Arroz", "Feijoada", "Couve", "Farofa", "Laranja"], Descricao = "Só às quartas e sábados",
            },
            doDia);
        db.PratosNaData.Add(new PratoNaData { PratoId = doDia.Id, Data = Regras.DataEmBrasilia(DateTimeOffset.UtcNow), Incluido = true });
        await db.SaveChangesAsync();
    }

    /// <summary>Segunda empresa conveniada com o mesmo restaurante, para ver o resumo separado por empresa.</summary>
    private static async Task CriarSegundaEmpresaAsync(RanguDbContext db)
    {
        if (await db.Empresas.AnyAsync(e => e.Codigo == "transportes")) return;
        var restaurante = await db.Restaurantes.FirstAsync(r => r.Cnpj == "22222222000191");
        var empresa = new Empresa
        {
            Nome = "Transportes Rio", Cnpj = "33333333000191", Codigo = "transportes", ValorSubsidio = 22m,
            TipoLogin = TipoLoginColaborador.Cpf,
        };
        db.Empresas.Add(empresa);
        db.Convenios.Add(new Convenio { EmpresaId = empresa.Id, RestauranteId = restaurante.Id, Inicio = new DateOnly(2026, 1, 1) });
        var filialRio = new Filial { EmpresaId = empresa.Id, Nome = "Rio de Janeiro", Cidade = "Rio de Janeiro", Uf = "RJ" };
        db.Filiais.Add(filialRio);
        db.Colaboradores.AddRange(
            ComSenha(new Colaborador { EmpresaId = empresa.Id, FilialId = filialRio.Id, Nome = "Diego Martins", Matricula = "T-501", Cpf = "11122233344", Setor = "Motoristas" }),
            ComSenha(new Colaborador { EmpresaId = empresa.Id, FilialId = filialRio.Id, Nome = "Elisa Ramos", Matricula = "T-502", Cpf = "55566677788", Setor = "Manutenção" }));
        await db.SaveChangesAsync();
    }

    private static async Task CriarEmpresaDemoAsync(IServiceProvider sp, RanguDbContext db)
    {

        var empresa = new Empresa
        {
            Nome = "Empresa Demo", Cnpj = "11111111000191", Codigo = "demo", ValorSubsidio = 25m,
            CobrancaColaborador = TipoCobrancaColaborador.Percentual, ValorCobranca = 20,
        };
        var filial = new Filial { EmpresaId = empresa.Id, Nome = "Matriz", Cidade = "São Paulo", Uf = "SP" };
        var restaurante = new Restaurante { Nome = "Restaurante Demo", Cnpj = "22222222000191", Cidade = "São Paulo", Uf = "SP" };
        db.AddRange(empresa, filial, restaurante);
        db.Convenios.Add(new Convenio { EmpresaId = empresa.Id, RestauranteId = restaurante.Id, Inicio = new DateOnly(2026, 1, 1), Delivery = true });
        db.Colaboradores.AddRange(
            ComSenha(new Colaborador { EmpresaId = empresa.Id, FilialId = filial.Id, Nome = "Ana Lima", Matricula = "1001", Setor = "Produção" }),
            new Colaborador { EmpresaId = empresa.Id, FilialId = filial.Id, Nome = "Bruno Costa", Matricula = "1002", Setor = "Logística" },
            new Colaborador { EmpresaId = empresa.Id, FilialId = filial.Id, Nome = "Carla Dias", Matricula = "1003", Setor = "Administrativo" });
        await db.SaveChangesAsync();

        var users = sp.GetRequiredService<UserManager<Usuario>>();
        await Criar(users, "admin@rangu.local", "Administração RefeClub", PerfilUsuario.AdminPlataforma);
        await Criar(users, "empresa@rangu.local", "RH Empresa Demo", PerfilUsuario.Empresa, empresaId: empresa.Id);
        await Criar(users, "restaurante@rangu.local", "Caixa Restaurante Demo", PerfilUsuario.Restaurante, restauranteId: restaurante.Id);
    }

    /// <summary>Colaborador que já fez o primeiro acesso (senha = Senha).</summary>
    private static Colaborador ComSenha(Colaborador c)
    {
        c.SenhaHash = new PasswordHasher<Colaborador>().HashPassword(c, Senha);
        c.CodigoAtivacao = null;
        return c;
    }

    private static async Task Criar(UserManager<Usuario> users, string email, string nome, PerfilUsuario perfil,
        Guid? empresaId = null, Guid? restauranteId = null)
    {
        var u = new Usuario
        {
            UserName = email, Email = email, EmailConfirmed = true, Nome = nome, Perfil = perfil,
            EmpresaId = empresaId, RestauranteId = restauranteId,
        };
        var r = await users.CreateAsync(u, Senha);
        if (!r.Succeeded) throw new InvalidOperationException(string.Join("; ", r.Errors.Select(e => e.Description)));
    }
}
