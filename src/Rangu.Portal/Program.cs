using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Rangu.Domain;
using Rangu.Infrastructure;
using Rangu.Portal;
using Rangu.Portal.Components;
using Rangu.Portal.Seguranca;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = Regras.PtBr;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddRanguInfrastructure(builder.Configuration);

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddIdentityCookies(c => c.ApplicationCookie?.Configure(o =>
    {
        o.LoginPath = "/entrar";
        o.AccessDeniedPath = "/";
        o.ExpireTimeSpan = TimeSpan.FromDays(14); // caixa do restaurante não deve ficar pedindo senha
        o.SlidingExpiration = true;
    }));
builder.Services.AddIdentityCore<Usuario>(o =>
    {
        o.Password.RequiredLength = 8;
        o.Password.RequireNonAlphanumeric = false;
        o.User.RequireUniqueEmail = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
    })
    .AddEntityFrameworkStores<RanguDbContext>()
    .AddSignInManager()
    .AddClaimsPrincipalFactory<FabricaDeClaims>()
    .AddDefaultTokenProviders();

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Politicas.Restaurante, p => p.RequireClaim(TiposClaim.Perfil, nameof(PerfilUsuario.Restaurante)).RequireClaim(TiposClaim.RestauranteId))
    .AddPolicy(Politicas.Empresa, p => p.RequireClaim(TiposClaim.Perfil, nameof(PerfilUsuario.Empresa)).RequireClaim(TiposClaim.EmpresaId))
    .AddPolicy(Politicas.Admin, p => p.RequireClaim(TiposClaim.Perfil, nameof(PerfilUsuario.AdminPlataforma)));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    await DadosDemo.CriarAsync(app.Services);
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapPost("/sair", async (SignInManager<Usuario> s) =>
{
    await s.SignOutAsync();
    return Results.LocalRedirect("/entrar");
});

app.Run();
