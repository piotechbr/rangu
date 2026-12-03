using System.Text.Json;
using Microsoft.JSInterop;
using Rangu.Shared;

namespace Rangu.App.Servicos;

/// <summary>Login do colaborador guardado no celular. Fica salvo para o QR funcionar sem internet.</summary>
public class Sessao(IJSRuntime js)
{
    private const string ChaveSessao = "rangu.sessao";
    private const string ChaveEmpresa = "rangu.empresa";

    private record Dados(string Token, PerfilColaborador Perfil, long DesvioMs);

    private Dados? dados;
    private bool carregada;

    public string? Token => dados?.Token;
    public PerfilColaborador? Perfil => dados?.Perfil;
    public bool Logado => dados is not null;

    /// <summary>Diferença entre o relógio do servidor e o do celular.</summary>
    public TimeSpan Desvio => TimeSpan.FromMilliseconds(dados?.DesvioMs ?? 0);

    public DateTimeOffset Agora => DateTimeOffset.UtcNow + Desvio;

    public async Task<bool> CarregarAsync()
    {
        if (carregada) return Logado;
        carregada = true;
        var json = await js.InvokeAsync<string?>("rangu.ler", ChaveSessao);
        if (json is not null)
        {
            try { dados = JsonSerializer.Deserialize<Dados>(json); }
            catch (JsonException) { dados = null; }
        }
        return Logado;
    }

    public Task EntrarAsync(RespostaEntrar r) => GravarAsync(new Dados(r.Token, r.Perfil, DesvioDe(r.Perfil)));

    public Task AtualizarPerfilAsync(PerfilColaborador p) =>
        dados is null ? Task.CompletedTask : GravarAsync(dados with { Perfil = p, DesvioMs = DesvioDe(p) });

    public async Task SairAsync()
    {
        dados = null;
        await js.InvokeVoidAsync("rangu.apagar", ChaveSessao);
    }

    public ValueTask<string?> EmpresaLembradaAsync() => js.InvokeAsync<string?>("rangu.ler", ChaveEmpresa);

    public ValueTask LembrarEmpresaAsync(string codigo) => js.InvokeVoidAsync("rangu.gravar", ChaveEmpresa, codigo);

    private async Task GravarAsync(Dados d)
    {
        dados = d;
        carregada = true;
        await js.InvokeVoidAsync("rangu.gravar", ChaveSessao, JsonSerializer.Serialize(d));
    }

    private static long DesvioDe(PerfilColaborador p) => (long)(p.AgoraServidor - DateTimeOffset.UtcNow).TotalMilliseconds;
}
