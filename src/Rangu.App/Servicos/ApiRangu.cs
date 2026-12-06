using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Rangu.Shared;

namespace Rangu.App.Servicos;

public record Resposta<T>(T? Valor, string? Erro, bool SemInternet = false)
{
    public bool Ok => Erro is null;
}

public class ApiRangu(HttpClient http, Sessao sessao, NavigationManager nav)
{
    public Task<Resposta<EmpresaPublica>> EmpresaAsync(string codigo) =>
        EnviarAsync<EmpresaPublica>(HttpMethod.Get, $"api/colaborador/empresa/{Uri.EscapeDataString(codigo.Trim().ToLowerInvariant())}");

    public Task<Resposta<RespostaEntrar>> EntrarAsync(PedidoEntrar p) => EnviarAsync<RespostaEntrar>(HttpMethod.Post, "api/colaborador/entrar", p);

    public Task<Resposta<RespostaEntrar>> AtivarAsync(PedidoAtivar p) => EnviarAsync<RespostaEntrar>(HttpMethod.Post, "api/colaborador/ativar", p);

    public Task<Resposta<RespostaEntrar>> CadastrarAsync(PedidoCadastro p) => EnviarAsync<RespostaEntrar>(HttpMethod.Post, "api/colaborador/cadastro", p);

    public Task<Resposta<PerfilColaborador>> EuAsync() => EnviarAsync<PerfilColaborador>(HttpMethod.Get, "api/colaborador/eu");

    public Task<Resposta<Historico>> HistoricoAsync(int ano, int mes) =>
        EnviarAsync<Historico>(HttpMethod.Get, $"api/colaborador/historico?ano={ano}&mes={mes}");

    public Task<Resposta<List<RestauranteConveniado>>> RestaurantesAsync() =>
        EnviarAsync<List<RestauranteConveniado>>(HttpMethod.Get, "api/colaborador/restaurantes");

    public Task<Resposta<List<MeuPedido>>> PedidosDeHojeAsync() => EnviarAsync<List<MeuPedido>>(HttpMethod.Get, "api/colaborador/pedidos-hoje");

    public Task<Resposta<MeuPedido>> PedirAsync(PedidoNovo p) => EnviarAsync<MeuPedido>(HttpMethod.Post, "api/colaborador/pedidos", p);

    public Task<Resposta<object>> CancelarPedidoAsync(Guid id) => EnviarAsync<object>(HttpMethod.Post, $"api/colaborador/pedidos/{id}/cancelar");

    public Task<Resposta<object>> AvisarNaoRecebidoAsync(Guid id) => EnviarAsync<object>(HttpMethod.Post, $"api/colaborador/pedidos/{id}/nao-recebi");

    public Task<Resposta<object>> TrocarSenhaAsync(PedidoTrocarSenha p) => EnviarAsync<object>(HttpMethod.Post, "api/colaborador/senha", p);

    private async Task<Resposta<T>> EnviarAsync<T>(HttpMethod metodo, string url, object? corpo = null)
    {
        using var req = new HttpRequestMessage(metodo, url);
        if (corpo is not null) req.Content = JsonContent.Create(corpo);
        if (sessao.Token is { } token) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage resp;
        try
        {
            resp = await http.SendAsync(req);
        }
        catch (HttpRequestException)
        {
            return new Resposta<T>(default, "Sem conexão com a internet.", SemInternet: true);
        }

        using (resp)
        {
            if (resp.IsSuccessStatusCode)
                return new Resposta<T>(resp.StatusCode == HttpStatusCode.NoContent ? default : await resp.Content.ReadFromJsonAsync<T>(), null);

            if (resp.StatusCode == HttpStatusCode.Unauthorized && sessao.Logado)
            {
                // Token vencido ou colaborador desligado: volta para o login.
                await sessao.SairAsync();
                nav.NavigateTo("entrar");
                return new Resposta<T>(default, "Sua sessão terminou. Entre de novo.");
            }
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                return new Resposta<T>(default, "Muitas tentativas. Aguarde um minuto e tente de novo.");

            try
            {
                var p = await resp.Content.ReadFromJsonAsync<Problema>();
                return new Resposta<T>(default, p?.Mensagem ?? "Algo deu errado. Tente de novo.");
            }
            catch
            {
                return new Resposta<T>(default, "Algo deu errado. Tente de novo.");
            }
        }
    }
}
