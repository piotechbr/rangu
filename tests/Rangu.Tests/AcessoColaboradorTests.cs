using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Infrastructure;
using Rangu.Shared;

namespace Rangu.Tests;

public class AcessoColaboradorTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private readonly RelogioFixo _relogio = new(DateTimeOffset.Parse("2026-12-03T15:00:00Z"));

    private async Task<(Empresa empresa, Colaborador colaborador)> CenarioAsync(TipoLoginColaborador tipo = TipoLoginColaborador.Matricula)
    {
        await using var db = pg.NovoContexto();
        var sufixo = Random.Shared.NextInt64(10_000_000_000_000, 99_999_999_999_999).ToString();
        var empresa = new Empresa { Nome = "Empresa", Cnpj = sufixo, Codigo = "e" + sufixo, TipoLogin = tipo, ValorSubsidio = 20m };
        var c = new Colaborador { EmpresaId = empresa.Id, Nome = "João", Matricula = "77", Cpf = "12345678901", Usuario = "joao" };
        db.AddRange(empresa, c);
        await db.SaveChangesAsync();
        return (empresa, c);
    }

    private AcessoColaboradorService Servico(RanguDbContext db) => new(db, _relogio);

    [Fact]
    public async Task Primeiro_acesso_cria_senha_e_o_codigo_nao_serve_de_novo()
    {
        var (e, c) = await CenarioAsync();
        await using var db = pg.NovoContexto();
        var s = Servico(db);

        Assert.NotNull((await s.EntrarAsync(new PedidoEntrar(e.Codigo, "77", "qualquer"))).Erro); // ainda sem senha

        var r = await s.AtivarAsync(new PedidoAtivar(e.Codigo.ToUpper(), " 77 ", c.CodigoAtivacao!.ToLower(), "segredo1"));
        Assert.Null(r.Erro);

        Assert.NotNull((await s.AtivarAsync(new PedidoAtivar(e.Codigo, "77", c.CodigoAtivacao!, "outra123"))).Erro);
        Assert.Null((await s.EntrarAsync(new PedidoEntrar(e.Codigo, "77", "segredo1"))).Erro);
        Assert.Equal(LoginInvalido, (await s.EntrarAsync(new PedidoEntrar(e.Codigo, "77", "errada"))).Erro);
    }

    private const string LoginInvalido = "Login ou senha incorretos.";

    [Fact]
    public async Task Bloqueia_depois_de_cinco_erros_e_libera_depois_do_tempo()
    {
        var (e, c) = await CenarioAsync();
        await using (var db = pg.NovoContexto())
            Assert.Null((await Servico(db).AtivarAsync(new PedidoAtivar(e.Codigo, "77", c.CodigoAtivacao!, "segredo1"))).Erro);

        for (var i = 0; i < AcessoColaboradorService.TentativasAteBloquear; i++)
        {
            await using var db = pg.NovoContexto();
            await Servico(db).EntrarAsync(new PedidoEntrar(e.Codigo, "77", "errada"));
        }

        await using (var db = pg.NovoContexto())
            Assert.Contains("Muitas tentativas", (await Servico(db).EntrarAsync(new PedidoEntrar(e.Codigo, "77", "segredo1"))).Erro);

        _relogio.Agora += AcessoColaboradorService.TempoBloqueio + TimeSpan.FromSeconds(1);
        await using (var db = pg.NovoContexto())
            Assert.Null((await Servico(db).EntrarAsync(new PedidoEntrar(e.Codigo, "77", "segredo1"))).Erro);
    }

    [Theory]
    [InlineData(TipoLoginColaborador.Cpf, "123.456.789-01")]
    [InlineData(TipoLoginColaborador.Usuario, "JOAO")]
    public async Task Login_por_CPF_ou_usuario(TipoLoginColaborador tipo, string login)
    {
        var (e, c) = await CenarioAsync(tipo);
        await using var db = pg.NovoContexto();
        Assert.Null((await Servico(db).AtivarAsync(new PedidoAtivar(e.Codigo, login, c.CodigoAtivacao!, "segredo1"))).Erro);
    }

    [Fact]
    public async Task Colaborador_desligado_nao_entra_e_perde_o_perfil()
    {
        var (e, c) = await CenarioAsync();
        await using (var db = pg.NovoContexto())
        {
            Assert.Null((await Servico(db).AtivarAsync(new PedidoAtivar(e.Codigo, "77", c.CodigoAtivacao!, "segredo1"))).Erro);
            await db.Colaboradores.Where(x => x.Id == c.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Ativo, false));
        }
        await using (var db = pg.NovoContexto())
        {
            Assert.NotNull((await Servico(db).EntrarAsync(new PedidoEntrar(e.Codigo, "77", "segredo1"))).Erro);
            Assert.Null(await Servico(db).PerfilAsync(c.Id));
        }
    }
}
