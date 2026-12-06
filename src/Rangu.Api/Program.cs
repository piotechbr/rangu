using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Rangu.Domain;
using Rangu.Infrastructure;
using Rangu.Shared;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = Regras.PtBr;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddRanguInfrastructure(builder.Configuration);

var chaveJwt = builder.Configuration["Jwt:Chave"] is { Length: >= 32 } k
    ? new SymmetricSecurityKey(Encoding.UTF8.GetBytes(k))
    : throw new InvalidOperationException("Jwt:Chave não configurada (mínimo 32 caracteres).");
const string Emissor = "rangu";
// Token longo: o app precisa mostrar o QR mesmo sem internet. Colaborador desligado é barrado no restaurante.
var validadeToken = TimeSpan.FromDays(90);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = Emissor,
            ValidAudience = Emissor,
            IssuerSigningKey = chaveJwt,
            NameClaimType = JwtRegisteredClaimNames.Sub,
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("acesso", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseWebAssemblyDebugging();
}

app.UseHttpsRedirection();

// App do colaborador (Blazor WebAssembly / PWA) servido pela própria API.
app.MapStaticAssets(); // nomes com hash do .NET 10 e index.html com os nomes já resolvidos

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/saude", () => Results.Ok(new { status = "ok" }));

var api = app.MapGroup("/api/colaborador");

api.MapGet("/empresa/{codigo}", async (string codigo, AcessoColaboradorService s, RanguDbContext db, CancellationToken ct) =>
{
    if (await s.EmpresaPorCodigoAsync(codigo, ct) is not { } e)
        return Results.NotFound(new Problema("Empresa não encontrada. Confira o código da empresa."));
    // Restaurante cliente direto: manda os locais de entrega para o autocadastro.
    var locais = e.ClienteDireto
        ? await db.Filiais.Where(f => f.EmpresaId == e.Id && f.Ativa).OrderBy(f => f.Nome).Select(f => new LocalEntrega(f.Id, f.Nome)).ToListAsync(ct)
        : null;
    return Results.Ok(new EmpresaPublica(e.Codigo, e.Nome, e.TipoLogin.ToString(), AcessoColaboradorService.RotuloLogin(e.TipoLogin), e.ClienteDireto, locais));
})
    .RequireRateLimiting("acesso");

// Autocadastro do cliente pelo link do restaurante cliente direto.
api.MapPost("/cadastro", async (PedidoCadastro p, AcessoColaboradorService s, CancellationToken ct) =>
        await Responder(await s.CadastrarAsync(p, ct), s, ct))
    .RequireRateLimiting("acesso");

api.MapPost("/entrar", async (PedidoEntrar p, AcessoColaboradorService s, CancellationToken ct) =>
        await Responder(await s.EntrarAsync(p, ct), s, ct))
    .RequireRateLimiting("acesso");

api.MapPost("/ativar", async (PedidoAtivar p, AcessoColaboradorService s, CancellationToken ct) =>
        await Responder(await s.AtivarAsync(p, ct), s, ct))
    .RequireRateLimiting("acesso");

var logado = api.MapGroup("").RequireAuthorization();

logado.MapGet("/eu", async (ClaimsPrincipal u, AcessoColaboradorService s, CancellationToken ct) =>
    await s.PerfilAsync(Id(u), ct) is { } perfil ? Results.Ok(perfil) : Results.Unauthorized());

logado.MapGet("/historico", async (int ano, int mes, ClaimsPrincipal u, AcessoColaboradorService s, CancellationToken ct) =>
    mes is < 1 or > 12 || ano is < 2020 or > 2100
        ? Results.BadRequest(new Problema("Mês inválido."))
        : Results.Ok(await s.HistoricoAsync(Id(u), ano, mes, ct)));

logado.MapPost("/senha", async (PedidoTrocarSenha p, ClaimsPrincipal u, AcessoColaboradorService s, CancellationToken ct) =>
        await s.TrocarSenhaAsync(Id(u), p, ct) is { } erro ? Results.BadRequest(new Problema(erro)) : Results.NoContent())
    .RequireRateLimiting("acesso");


// Restaurantes conveniados com a empresa do colaborador, com o cardápio de hoje (horário de Brasília).
logado.MapGet("/restaurantes", async (ClaimsPrincipal u, CardapioService s, TimeProvider relogio, CancellationToken ct) =>
    Results.Ok(await s.ConveniadosAsync(Id(u), relogio.GetUtcNow(), ct)));

// Pedidos de entrega: um para si por dia (e outros para terceiros, se o restaurante aceitar), até o horário limite.
logado.MapGet("/pedidos-hoje", async (ClaimsPrincipal u, PedidoService s, CancellationToken ct) =>
    Results.Ok(await s.DeHojeAsync(Id(u), ct)));

logado.MapPost("/pedidos", async (PedidoNovo novo, ClaimsPrincipal u, PedidoService s, CancellationToken ct) =>
{
    var r = await s.PedirAsync(Id(u), novo, ct);
    return r.Pedido is { } p ? Results.Ok(p) : Results.BadRequest(new Problema(r.Erro!));
});

logado.MapPost("/pedidos/{id:guid}/cancelar", async (Guid id, ClaimsPrincipal u, PedidoService s, CancellationToken ct) =>
    await s.CancelarAsync(Id(u), id, ct) is { } erro ? Results.BadRequest(new Problema(erro)) : Results.NoContent());

// A entrega não chegou: o restaurante vê o aviso na lista de pedidos.
logado.MapPost("/pedidos/{id:guid}/nao-recebi", async (Guid id, ClaimsPrincipal u, PedidoService s, CancellationToken ct) =>
    await s.AvisarNaoRecebidoAsync(Id(u), id, ct) is { } erro ? Results.BadRequest(new Problema(erro)) : Results.NoContent());

// Fotos dos pratos (mesmo esquema do portal: cada foto nova tem id novo, então pode ficar em cache para sempre).
app.MapGet("/imagens/{id:guid}", async (Guid id, bool? mini, RanguDbContext db, HttpContext http, CancellationToken ct) =>
{
    var bytes = await db.Imagens.Where(i => i.Id == id)
        .Select(i => mini == true ? i.Miniatura : i.Conteudo).FirstOrDefaultAsync(ct);
    if (bytes is null) return Results.NotFound();
    http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
    return Results.File(bytes, "image/jpeg");
});

app.MapFallbackToFile("index.html");

app.Run();

async Task<IResult> Responder(ResultadoAcesso r, AcessoColaboradorService s, CancellationToken ct)
{
    if (r.Colaborador is not { } c) return Results.BadRequest(new Problema(r.Erro!));
    var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = Emissor,
        Audience = Emissor,
        Expires = DateTime.UtcNow.Add(validadeToken),
        SigningCredentials = new SigningCredentials(chaveJwt, SecurityAlgorithms.HmacSha256),
        Subject = new ClaimsIdentity([
            new Claim(JwtRegisteredClaimNames.Sub, c.Id.ToString()),
            new Claim("emp", c.EmpresaId.ToString()),
        ]),
    });
    return Results.Ok(new RespostaEntrar(token, (await s.PerfilAsync(c.Id, ct))!));
}

static Guid Id(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
