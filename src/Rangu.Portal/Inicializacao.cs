using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rangu.Domain;
using Rangu.Infrastructure;

namespace Rangu.Portal;

/// <summary>
/// Fora de Development: aplica as migrações e, se ainda não houver nenhum administrador,
/// cria o primeiro com Rangu:AdminEmail e Rangu:AdminSenha (variáveis de ambiente no Render).
/// </summary>
public static class Inicializacao
{
    public static async Task PrepararAsync(IServiceProvider sp, IConfiguration config, ILogger log)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RanguDbContext>();
        await db.Database.MigrateAsync();

        if (await db.Users.AnyAsync(u => u.Perfil == PerfilUsuario.AdminPlataforma)) return;

        var email = config["Rangu:AdminEmail"];
        var senha = config["Rangu:AdminSenha"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(senha))
        {
            log.LogWarning("Nenhum administrador cadastrado. Defina Rangu__AdminEmail e Rangu__AdminSenha para criar o primeiro.");
            return;
        }

        var users = scope.ServiceProvider.GetRequiredService<UserManager<Usuario>>();
        var admin = new Usuario
        {
            UserName = email, Email = email, EmailConfirmed = true,
            Nome = "Administração RefeClub", Perfil = PerfilUsuario.AdminPlataforma,
        };
        var r = await users.CreateAsync(admin, senha);
        if (r.Succeeded) log.LogInformation("Primeiro administrador criado: {Email}", email);
        else log.LogError("Não foi possível criar o administrador: {Erros}", string.Join("; ", r.Errors.Select(e => e.Description)));
    }
}
