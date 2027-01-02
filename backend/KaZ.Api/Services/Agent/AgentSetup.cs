using KaZ.Api.Data;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Chat;

namespace KaZ.Api.Services.Agent;

public static class AgentSetup
{
    /// <summary>Dipakai Program.cs dan test, supaya pemisahan usaha yang diuji sama dengan yang berjalan.</summary>
    public static IServiceCollection AddAgent(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<JobBusiness>();
        services.AddScoped<ICurrentBusiness>(provider => provider.GetRequiredService<JobBusiness>() is { BusinessId: not null } job
            ? job
            : new TokenCurrentBusiness(provider.GetRequiredService<IHttpContextAccessor>()));
        services.AddScoped<CashDataRepository>();
        services.AddScoped<AgentRepository>();
        services.AddScoped<AgentRunner>();
        services.AddScoped<RuleProposer>();
        services.AddScoped<AgentService>();
        services.AddScoped<ApprovalRepository>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<PromiseProposer>();
        services.AddScoped<ReplyRepository>();
        services.AddScoped<ReplyService>();
        services.AddScoped<ChatRepository>();
        services.AddScoped<ChatService>();
        services.AddSingleton<ChatGate>();
        services.AddSingleton<AgentJobQueue>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<RecheckQueue>();
        return services;
    }
}
