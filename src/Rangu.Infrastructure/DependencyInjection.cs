using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Rangu.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddRanguInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var conexao = config.GetConnectionString("Rangu")
                      ?? throw new InvalidOperationException("ConnectionStrings:Rangu não configurada.");

        // Fábrica para as telas (Blazor Server: um contexto curto por operação) e contexto por requisição para a API/serviços.
        services.AddDbContextFactory<RanguDbContext>(o => o.UseNpgsql(conexao, RanguDbContext.OpcoesNpgsql));
        services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<RanguDbContext>>().CreateDbContext());
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ImportacaoColaboradores>();
        services.AddScoped<ConsumoService>();
        services.AddScoped<FechamentoService>();
        services.AddScoped<AcessoColaboradorService>();
        services.AddScoped<CardapioService>();
        services.AddScoped<PedidoService>();
        services.AddScoped<ConvenioService>();
        services.AddScoped<CarteiraService>();
        return services;
    }
}
