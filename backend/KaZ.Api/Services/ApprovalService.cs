using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services;

/// <summary>
/// Persetujuan pemilik dan eksekutor. Agen tidak punya jalan ke sini.
/// Eksekusi hanya menyimpan pesan di kotak uji. Invoice, PO, dan kas tidak diubah di sini.
/// </summary>
public class ApprovalService(ApprovalRepository repository, AgentRepository agentRepository)
{
    private const string NotOpen = "Rencana ini sudah ditolak, diganti, atau dijalankan. Muat ulang halaman.";
    private const string NoContext = "Target rencana ini sudah tidak aktif.";
    private const string BreaksRule = "Rencana ini melanggar aturan yang sudah Anda simpan, jadi tidak bisa disetujui lagi. Susun ulang rencana.";
    private const string NothingSent = "Tidak ada pesan yang dikirim.";

    /// <param name="contentHash">Hash isi yang dilihat pemilik, supaya isi lain tidak ikut disetujui.</param>
    public async Task<ServiceResult<ApprovalResponse>> ApproveAsync(
        Guid actionId, string contentHash, CancellationToken cancellationToken)
    {
        if (await agentRepository.FindActionAsync(actionId, cancellationToken) is not { } found)
            return ServiceResult<ApprovalResponse>.NotFound("Aksi tidak ditemukan.");

        await using var transaction = await repository.BeginAsync(cancellationToken);
        if (!await repository.TryLockProposedAsync(found.Plan.Id, cancellationToken))
            return ServiceResult<ApprovalResponse>.Conflict(NotOpen);
        // Dibaca setelah rencana terkunci, jadi statusnya tidak bisa berubah lagi di tengah jalan.
        var action = (await repository.GetActionsAsync(found.Plan.Id, cancellationToken)).Single(a => a.Id == actionId);
        if (action.Status != PlanActionStatus.Pending)
            return ServiceResult<ApprovalResponse>.Conflict("Aksi ini sudah diputuskan.");
        if (await GetContextAsync(found.Plan, cancellationToken) is not { } context)
            return ServiceResult<ApprovalResponse>.Conflict(NoContext);
        // Aturan bisa disimpan setelah rencana diajukan. Satu aksi yang melanggar membuat seluruh rencana tidak bisa dijalankan.
        if ((await repository.GetActionsAsync(found.Plan.Id, cancellationToken)).Exists(a => PlanPolicy.BreaksRule(context, ActionContent.ToProposed(a))))
            return ServiceResult<ApprovalResponse>.Conflict(BreaksRule);
        if (ActionContent.Of(context, ActionContent.ToProposed(action)) is not { } content)
            return ServiceResult<ApprovalResponse>.Conflict("Tagihan atau PO ini sudah dibayar. Susun ulang rencana.");
        if (content.Hash != contentHash)
            return ServiceResult<ApprovalResponse>.Conflict("Isi aksi berubah sejak ditampilkan. Periksa isinya, lalu setujui lagi.");

        var approval = new Approval
        {
            Id = Guid.NewGuid(), BusinessId = action.BusinessId, ActionId = action.Id,
            Decision = ApprovalDecision.Approved, PayloadHash = content.Hash, DecidedAt = DateTimeOffset.UtcNow
        };
        repository.Add(approval);
        action.Status = PlanActionStatus.Approved;
        await repository.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(new ApprovalResponse(action.Id, approval.DecidedAt));
    }

    /// <summary>Menjalankan semua aksi atau tidak sama sekali. Permintaan yang diulang tidak mengirim pesan kedua.</summary>
    public async Task<ServiceResult<ExecutionResponse>> ExecuteAsync(Guid planId, CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginAsync(cancellationToken);
        var isLocked = await repository.TryLockProposedAsync(planId, cancellationToken);
        if (await repository.FindPlanAsync(planId, cancellationToken) is not { } plan)
            return ServiceResult<ExecutionResponse>.NotFound("Rencana tidak ditemukan.");
        var actions = await repository.GetActionsAsync(planId, cancellationToken);
        if (!isLocked)
            return plan.Status == PlanStatus.Executed
                ? new(new ExecutionResponse(planId, actions.Count))
                : ServiceResult<ExecutionResponse>.Conflict(NotOpen);

        var undecided = actions.Count(a => a.Status != PlanActionStatus.Approved);
        if (undecided > 0 || actions.Count == 0)
            return ServiceResult<ExecutionResponse>.Conflict($"Masih ada {undecided} aksi yang belum Anda setujui. {NothingSent}");
        if (await GetContextAsync(plan, cancellationToken) is not { } context)
            return ServiceResult<ExecutionResponse>.Conflict(NoContext);

        // Status aksi saja tidak cukup. Harus ada persetujuan tersimpan untuk isi yang sama persis.
        var approvals = await repository.GetLatestApprovalsAsync(planId, cancellationToken);
        var rows = actions.ConvertAll(a => (Action: a, Content: ActionContent.Of(context, ActionContent.ToProposed(a))));
        var invalid = rows.FindAll(r => r.Content is null
            || approvals.GetValueOrDefault(r.Action.Id) is not { Decision: ApprovalDecision.Approved } approval
            || approval.PayloadHash != r.Content.Hash);
        if (invalid.Count > 0)
        {
            invalid.ForEach(r => r.Action.Status = PlanActionStatus.Pending);
            await repository.SaveAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ServiceResult<ExecutionResponse>.Conflict(
                $"Persetujuan {invalid.Count} aksi batal karena isinya berubah atau belum tercatat. {NothingSent} Periksa lagi aksi itu.");
        }

        var result = PlanPolicy.Evaluate(context, actions.ConvertAll(ActionContent.ToProposed));
        if (result.Projection is not { TargetMet: true })
            return ServiceResult<ExecutionResponse>.Conflict(
                $"{result.Error ?? "Dengan data terbaru, rencana ini tidak lagi mencapai target."} {NothingSent} Susun ulang rencana.");

        foreach (var (action, content) in rows)
        {
            action.Status = PlanActionStatus.Executed;
            repository.Add(new OutboundMessage
            {
                Id = Guid.NewGuid(), BusinessId = action.BusinessId, ActionId = action.Id,
                Recipient = content!.Recipient, Body = content.Body, SentAt = DateTimeOffset.UtcNow
            });
        }
        await repository.SaveAsync(cancellationToken);
        await repository.MarkExecutedAsync(planId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(new ExecutionResponse(planId, actions.Count));
    }

    private async Task<AgentContext?> GetContextAsync(Plan plan, CancellationToken cancellationToken) =>
        await agentRepository.GetContextAsync(cancellationToken) is { } context && context.Cash.Goal.Id == plan.GoalId
            ? context : null;
}
