using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services;

/// <summary>Balasan pelanggan yang ditempel pemilik: LLM mengusulkan tanggal, pemilik mengonfirmasi, lalu kas dihitung ulang.</summary>
public class ReplyService(
    ReplyRepository repository, AgentRepository agentRepository, AgentService agent, PromiseProposer proposer)
{
    public async Task<ServiceResult<ReplyProposalResponse>> ReadAsync(
        Guid actionId, string reply, CancellationToken cancellationToken)
    {
        if (await agentRepository.FindActionAsync(actionId, cancellationToken) is not { Action: var action })
            return ServiceResult<ReplyProposalResponse>.NotFound("Aksi tidak ditemukan.");
        if (action.ActionType != PlanActionType.CollectInvoice || action.Status != PlanActionStatus.Executed)
            return ServiceResult<ReplyProposalResponse>.Conflict("Balasan hanya bisa dicatat untuk tagihan yang aksinya sudah dijalankan.");
        if (await agentRepository.GetContextAsync(cancellationToken) is not { } context)
            return ServiceResult<ReplyProposalResponse>.Conflict(AgentService.NoContext);
        if (context.Cash.Invoices.FirstOrDefault(i => i.Id == action.TargetId && i.Status == InvoiceStatus.Open) is not { } invoice)
            return ServiceResult<ReplyProposalResponse>.Conflict("Tagihan ini sudah lunas.");

        // Teksnya bisa ditempel berkali-kali, jadi setiap pembacaan memakai jatah yang sama dengan jalan agen.
        var started = await agent.TryStartLimitedAsync(context.Cash.Goal, AgentRunTrigger.PromiseProposal, cancellationToken);
        if (started.Value is not { } run) return new(null, started.Error, started.StatusCode);
        try
        {
            var (proposal, step) = await proposer.ProposeAsync(context, invoice, reply, cancellationToken);
            await agentRepository.AddStepAsync(run, 1, step, cancellationToken);
            var message = new InboundMessage
            {
                Id = Guid.NewGuid(), BusinessId = action.BusinessId, InvoiceId = invoice.Id, Body = reply, ProposedDate = proposal.PromisedDate
            };
            await repository.AddAsync(message, cancellationToken);
            await agentRepository.FinishRunAsync(run, proposal.FromLlm ? AgentRunStatus.Completed : AgentRunStatus.Failed);
            return new(new ReplyProposalResponse(message.Id, proposal.PromisedDate, proposal.FromLlm));
        }
        catch
        {
            await agentRepository.MarkRunFailedAsync(run);
            throw;
        }
    }

    /// <summary>Janji tersimpan lebih dulu, jadi tidak hilang walaupun agen tidak bisa langsung dijalankan.</summary>
    public async Task<ServiceResult<PromiseResponse>> ConfirmAsync(
        Guid messageId, DateOnly promisedDate, CancellationToken cancellationToken)
    {
        if (await repository.FindAsync(messageId, cancellationToken) is not { } message)
            return ServiceResult<PromiseResponse>.NotFound("Balasan tidak ditemukan.");
        if (await agentRepository.GetContextAsync(cancellationToken) is not { } before)
            return ServiceResult<PromiseResponse>.Conflict(AgentService.NoContext);
        if (promisedDate < before.Today)
            return ServiceResult<PromiseResponse>.Invalid("Tanggal janji sudah lewat.");
        if (!await repository.TryConfirmAsync(message, promisedDate, cancellationToken))
            return ServiceResult<PromiseResponse>.Conflict("Balasan ini sudah dikonfirmasi atau tagihannya sudah lunas.");

        var started = await agent.StartAsync(AgentRunTrigger.CustomerReplied, cancellationToken);
        return new(new PromiseResponse(promisedDate, started.Value?.RunId, started.Error));
    }
}
