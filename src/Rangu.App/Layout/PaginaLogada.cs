using Microsoft.AspNetCore.Components;
using Rangu.App.Servicos;

namespace Rangu.App.Layout;

/// <summary>Base das páginas que exigem login: sem sessão salva, manda para a tela de entrar.</summary>
public abstract class PaginaLogada : ComponentBase
{
    [Inject] protected Sessao Sessao { get; set; } = default!;
    [Inject] protected ApiRangu Api { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;

    protected bool Pronta { get; private set; }

    protected sealed override async Task OnInitializedAsync()
    {
        if (!await Sessao.CarregarAsync())
        {
            Nav.NavigateTo("entrar", replace: true);
            return;
        }
        Pronta = true;
        await AoAbrirAsync();
    }

    protected virtual Task AoAbrirAsync() => Task.CompletedTask;
}
