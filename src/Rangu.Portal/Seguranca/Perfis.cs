using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rangu.Domain;
using Rangu.Infrastructure;

namespace Rangu.Portal.Seguranca;

public static class TiposClaim
{
    public const string Perfil = "rangu:perfil";
    public const string Nome = "rangu:nome";
    public const string EmpresaId = "rangu:empresa";
    public const string RestauranteId = "rangu:restaurante";
    /// <summary>Restaurante cliente direto (tem clientes próprios no app): mostra Clientes e Locais no menu.</summary>
    public const string ClienteDireto = "rangu:cliente-direto";
}

public static class ClaimsExtensoes
{

    public static Guid? RestauranteId(this ClaimsPrincipal u) =>
        Guid.TryParse(u.FindFirstValue(TiposClaim.RestauranteId), out var id) ? id : null;

    public static Guid? EmpresaId(this ClaimsPrincipal u) =>
        Guid.TryParse(u.FindFirstValue(TiposClaim.EmpresaId), out var id) ? id : null;

    public static Guid UsuarioId(this ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static bool ClienteDireto(this ClaimsPrincipal u) => u.HasClaim(TiposClaim.ClienteDireto, "1");

    public static string Nome(this ClaimsPrincipal u) => u.FindFirstValue(TiposClaim.Nome) ?? u.Identity?.Name ?? "";

    public static PerfilUsuario? Perfil(this ClaimsPrincipal u) =>
        Enum.TryParse<PerfilUsuario>(u.FindFirstValue(TiposClaim.Perfil), out var p) ? p : null;
}

public static class Politicas
{
    public const string Restaurante = nameof(Restaurante);
    public const string Empresa = nameof(Empresa);
    public const string Admin = nameof(Admin);
}

/// <summary>Coloca perfil, nome e a empresa/restaurante do usuário no cookie de login.</summary>
public class FabricaDeClaims(UserManager<Usuario> users, IOptions<IdentityOptions> options, IDbContextFactory<RanguDbContext> banco)
    : UserClaimsPrincipalFactory<Usuario>(users, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(Usuario u)
    {
        var id = await base.GenerateClaimsAsync(u);
        id.AddClaim(new Claim(TiposClaim.Perfil, u.Perfil.ToString()));
        id.AddClaim(new Claim(TiposClaim.Nome, u.Nome));
        if (u.EmpresaId is { } e) id.AddClaim(new Claim(TiposClaim.EmpresaId, e.ToString()));
        if (u.RestauranteId is { } r)
        {
            id.AddClaim(new Claim(TiposClaim.RestauranteId, r.ToString()));
            await using var db = await banco.CreateDbContextAsync();
            if (await db.Empresas.AnyAsync(e => e.RestauranteProprioId == r && e.Ativa)) id.AddClaim(new Claim(TiposClaim.ClienteDireto, "1"));
        }
        return id;
    }
}
