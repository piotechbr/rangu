using Rangu.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddRanguInfrastructure(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseWebAssemblyDebugging();
}

app.UseHttpsRedirection();

// App do colaborador (Blazor WebAssembly / PWA) servido pela própria API.
app.UseBlazorFrameworkFiles();
app.UseStaticFiles();

app.MapGet("/api/saude", () => Results.Ok(new { status = "ok" }));

app.MapFallbackToFile("index.html");

app.Run();
