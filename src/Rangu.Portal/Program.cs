using System.Globalization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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

// Chaves no banco: sem isso, cada publicação no Render derrubaria o login de todos.
builder.Services.AddDataProtection()
    .PersistKeysToDbContext<RanguDbContext>()
    .SetApplicationName("rangu");

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<Rangu.Portal.Components.Shared.Carregamento>();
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
    await Inicializacao.PrepararAsync(app.Services, app.Configuration, app.Logger);
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapGet("/saude", () => Results.Ok("ok"));

// Fotos dos pratos. Cada troca de foto gera um id novo, então o navegador pode guardar para sempre.
app.MapGet("/imagens/{id:guid}", async (Guid id, bool? mini, IDbContextFactory<RanguDbContext> banco, HttpContext http) =>
{
    await using var db = await banco.CreateDbContextAsync();
    var bytes = await db.Imagens.Where(i => i.Id == id)
        .Select(i => mini == true ? i.Miniatura : i.Conteudo).FirstOrDefaultAsync();
    if (bytes is null) return Results.NotFound();
    http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
    return Results.File(bytes, "image/jpeg");
});

// Depois de trocar a senha: emite o cookie de novo com o carimbo de segurança novo (as outras sessões caem).
app.MapGet("/conta/renovar", async (SignInManager<Usuario> s, HttpContext http) =>
{
    var u = await s.UserManager.GetUserAsync(http.User);
    if (u is null) return Results.LocalRedirect("/entrar");
    await s.RefreshSignInAsync(u);
    return Results.LocalRedirect("/conta?senha=trocada");
}).RequireAuthorization();

app.MapPost("/sair", async (SignInManager<Usuario> s) =>
{
    await s.SignOutAsync();
    return Results.LocalRedirect("/entrar");
});

app.Run();
