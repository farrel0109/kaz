using System.Text.Json.Serialization;
using KaZ.Api.Data;
using KaZ.Api.Repositories;
using KaZ.Api.Services;
using KaZ.Api.Services.Agent;
using KaZ.Api.Services.Chat;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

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
builder.Services.AddScoped<DataEntryRepository>();
builder.Services.AddScoped<DataEntryService>();
builder.Services.AddScoped<PaymentRepository>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<SupplierAnswerRepository>();
builder.Services.AddScoped<SupplierAnswerService>();
builder.Services.AddAgent();
builder.Services.AddHostedService<AgentWorker>();
builder.Services.AddHostedService<RecheckWorker>();
builder.Services.AddHostedService<MorningCheckWorker>();
builder.Services.AddScoped<BusinessRepository>();
builder.Services.AddHostedService<DemoCleanupWorker>();
builder.Services.AddOptions<DemoOptions>().BindConfiguration("Demo")
    .Validate(o => o.IsValid(), "Semua nilai di bagian Demo wajib diisi. Hanya RunsPerDay yang boleh 0.").ValidateOnStart();
builder.Services.AddScoped<BusinessService>();
builder.Services.AddScoped<GoalService>();
builder.Services.AddSingleton<FailedLoginLimit>();
builder.Services.AddOptions<BusinessOptions>().BindConfiguration("Business")
    .Validate(o => o.IsValid(), "Semua nilai di bagian Business wajib diisi. Hanya SharedRunsPerDay yang boleh 0.").ValidateOnStart();
builder.Services.AddOptions<ChatOptions>().BindConfiguration("Chat")
    .Validate(o => o.IsValid(), "Semua nilai di bagian Chat wajib diisi. Hanya MessagesPerDay yang boleh 0.").ValidateOnStart();
builder.Services.AddSessionRateLimit();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
builder.Services.Configure<GeminiOptions>(builder.Configuration.GetSection("Gemini"));
builder.Services.AddHttpClient<ILlmClient, GeminiClient>(http =>
    {
        http.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
        http.Timeout = Timeout.InfiniteTimeSpan; // Batas waktu diatur per percobaan di GeminiClient.
    })
    .RedactLoggedHeaders(["x-goog-api-key"]);

// Semua endpoint wajib memakai token, kecuali yang diberi AllowAnonymous.
builder.Services.AddAuthentication(BearerTokenDefaults.AuthenticationScheme).AddBearerToken(
    options => options.BearerTokenExpiration = builder.Configuration.GetValue<TimeSpan>("Demo:SessionLifetime"));
// Token ditandatangani dengan kunci ini. Tanpa folder tetap, semua sesi berakhir setiap kali container diganti.
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
    builder.Services.AddDataProtection().SetApplicationName("KaZ").PersistKeysToFileSystem(new DirectoryInfo(keysPath));
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseHttpsRedirection();

// Di Docker, hasil build frontend ada di wwwroot. Saat pengembangan folder itu tidak ada dan halamannya dilayani Vite.
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // Nama berkas di /assets berubah setiap kali isinya berubah, jadi boleh disimpan lama.
    // Berkas lain, terutama index.html, harus ditanyakan dulu ke server supaya versi baru langsung terpakai.
    OnPrepareResponse = file => file.Context.Response.Headers.CacheControl =
        file.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
});

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();
