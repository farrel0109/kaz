using System.Text.Json.Serialization;
using KaZ.Api.Data;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentBusiness, TokenCurrentBusiness>();
builder.Services.AddDbContext<AppDbContext>(options => AppDbContext.Configure(
    options,
    builder.Configuration.GetConnectionString("Default")
        ?? throw new InvalidOperationException("ConnectionStrings:Default belum diatur. Simpan lewat dotnet user-secrets.")));

builder.Services.AddScoped<InvoiceRepository>();
builder.Services.AddScoped<InvoiceService>();
builder.Services.AddScoped<PurchaseOrderRepository>();
builder.Services.AddScoped<PurchaseOrderService>();
builder.Services.AddScoped<CashEntryRepository>();
builder.Services.AddScoped<CashEntryService>();
builder.Services.AddScoped<CashDataRepository>();
builder.Services.AddScoped<CashPlanService>();
builder.Services.AddScoped<AgentRepository>();
builder.Services.AddScoped<AgentRunner>();
builder.Services.AddScoped<RuleProposer>();
builder.Services.AddScoped<AgentService>();
builder.Services.Configure<GeminiOptions>(builder.Configuration.GetSection("Gemini"));
builder.Services.AddHttpClient<ILlmClient, GeminiClient>(http =>
    {
        http.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
        http.Timeout = Timeout.InfiniteTimeSpan; // Batas waktu diatur per percobaan di GeminiClient.
    })
    .RedactLoggedHeaders(["x-goog-api-key"]);

// Semua endpoint wajib memakai token, kecuali yang diberi AllowAnonymous.
builder.Services.AddAuthentication(BearerTokenDefaults.AuthenticationScheme).AddBearerToken();
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

// Mengisi data demo lokal: dotnet run --project backend/KaZ.Api --launch-profile http -- seed-demo
if (args.Contains("seed-demo"))
{
    if (!app.Environment.IsDevelopment())
        throw new InvalidOperationException("seed-demo hanya boleh dijalankan di Development.");

    using var scope = app.Services.CreateScope();
    var added = await DemoData.SeedLocalAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    Console.WriteLine(added ? "Data demo ditambahkan." : "Data demo sudah ada, tidak ada yang diubah.");
    return;
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
