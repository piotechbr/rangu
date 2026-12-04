using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using Rangu.Infrastructure;
using Rangu.Portal.Seguranca;

namespace Rangu.Portal.Components.Shared;

/// <summary>Base das telas do RH: só enxerga os dados da própria empresa (EmpresaId vem do login).</summary>
[Authorize(Policy = Politicas.Empresa)]
public abstract class PaginaEmpresa : ComponentBase
{
    [CascadingParameter] private Task<AuthenticationState> Auth { get; set; } = default!;
    [Inject] protected IDbContextFactory<RanguDbContext> Banco { get; set; } = default!;
    [Inject] protected IServiceScopeFactory Escopos { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected Carregamento Carregando { get; set; } = default!;
    [Inject] protected IJSRuntime JS { get; set; } = default!;

    protected Guid EmpresaId { get; private set; }

    protected override async Task OnInitializedAsync()
    {
        EmpresaId = (await Auth).User.EmpresaId()!.Value;
    }

    // Recarrega também quando só o endereço muda (ex.: de .../novo para .../{id}): o Blazor reaproveita a tela.
    protected override Task OnParametersSetAsync() => Carregando.ExecutarAsync(CarregarAsync);

    protected virtual Task CarregarAsync() => Task.CompletedTask;

    protected async Task BaixarAsync(string nome, byte[] conteudo)
    {
        using var stream = new MemoryStream(conteudo);
        using var referencia = new DotNetStreamReference(stream);
        await JS.InvokeVoidAsync("rangu.baixar", nome, referencia);
    }
}

/// <summary>Base das telas da administração da plataforma.</summary>
[Authorize(Policy = Politicas.Admin)]
public abstract class PaginaAdmin : ComponentBase
{
    [Inject] protected IDbContextFactory<RanguDbContext> Banco { get; set; } = default!;
    [Inject] protected IServiceScopeFactory Escopos { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected Carregamento Carregando { get; set; } = default!;

    protected override Task OnParametersSetAsync() => Carregando.ExecutarAsync(CarregarAsync);

    protected virtual Task CarregarAsync() => Task.CompletedTask;
}

/// <summary>Base das telas do restaurante: só enxerga o próprio restaurante (RestauranteId vem do login).</summary>
[Authorize(Policy = Politicas.Restaurante)]
public abstract class PaginaRestaurante : ComponentBase
{
    [CascadingParameter] private Task<AuthenticationState> Auth { get; set; } = default!;
    [Inject] protected IDbContextFactory<RanguDbContext> Banco { get; set; } = default!;
    [Inject] protected CardapioService Cardapio { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected Carregamento Carregando { get; set; } = default!;
    [Inject] protected TimeProvider Relogio { get; set; } = default!;

    protected Guid RestauranteId { get; private set; }

    /// <summary>Hoje no horário de Brasília.</summary>
    protected DateOnly Hoje => Rangu.Domain.Regras.DataEmBrasilia(Relogio.GetUtcNow());

    protected override async Task OnInitializedAsync()
    {
        RestauranteId = (await Auth).User.RestauranteId()!.Value;
    }

    protected override Task OnParametersSetAsync() => Carregando.ExecutarAsync(CarregarAsync);

    protected virtual Task CarregarAsync() => Task.CompletedTask;
}
