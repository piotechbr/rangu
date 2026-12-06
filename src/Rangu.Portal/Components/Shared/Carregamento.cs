namespace Rangu.Portal.Components.Shared;

/// <summary>
/// Quantas telas estão carregando dados agora (uma instância por usuário conectado).
/// O layout mostra o ícone do RefeClub com o anel girando enquanto houver carregamento.
/// </summary>
public sealed class Carregamento
{
    private int _ativos;

    public bool Ativo => _ativos > 0;

    public event Action? Mudou;

    public async Task ExecutarAsync(Func<Task> acao)
    {
        Interlocked.Increment(ref _ativos);
        Mudou?.Invoke();
        try
        {
            await acao();
        }
        finally
        {
            Interlocked.Decrement(ref _ativos);
            Mudou?.Invoke();
        }
    }
}
