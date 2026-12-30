using System.Text.Json.Serialization;
using KaZ.Api.Data;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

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
builder.Services.AddScoped<CashPlanService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddAgent();
builder.Services.AddHostedService<AgentWorker>();
builder.Services.Configure<GeminiOptions>(builder.Configuration.GetSection("Gemini"));
builder.Services.AddHttpClient<ILlmClient, GeminiClient>(http =>
    {
        http.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
        http.Timeout = Timeout.InfiniteTimeSpan; // Batas waktu diatur per percobaan di GeminiClient.
    })
    .RedactLoggedHeaders(["x-goog-api-key"]);

// Semua endpoint wajib memakai token, kecuali yang diberi AllowAnonymous.
builder.Services.AddAuthentication(BearerTokenDefaults.AuthenticationScheme).AddBearerToken(
    options => options.BearerTokenExpiration = DemoData.SessionLifetime);
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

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
