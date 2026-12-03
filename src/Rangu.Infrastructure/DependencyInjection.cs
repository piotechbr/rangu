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

        services.AddDbContext<RanguDbContext>(o => o.UseNpgsql(conexao));
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ConsumoService>();
        services.AddScoped<FechamentoService>();
        services.AddScoped<AcessoColaboradorService>();
        return services;
    }
}
