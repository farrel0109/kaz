using KaZ.Api.Models;

namespace KaZ.Api.Services.Agent;

public sealed record RejectedAction(PlanActionType Type, Guid TargetId);

/// <param name="Rejected">Aksi yang sudah ditolak pemilik untuk target kas ini, dengan atau tanpa aturan.</param>
public sealed record AgentContext(
    CashData Cash, IReadOnlyList<Customer> Customers, IReadOnlyList<Supplier> Suppliers, IReadOnlyList<OwnerRule> Rules,
    IReadOnlySet<RejectedAction> Rejected)
{
    /// <summary>Tanggal mulai proyeksi. AgentRepository tidak membuat context jika catatan kas nyata belum ada.</summary>
    public DateOnly Today => CashEngine.StartDate(Cash)!.Value;
}

/// <summary>Pemeriksaan backend yang tidak bergantung pada LLM: aturan pemilik, lalu simulasi mesin kas.</summary>
public static class PlanPolicy
{
    public static CashResult Evaluate(AgentContext context, IReadOnlyList<ProposedAction> actions)
    {
        if (actions.Any(a => a is not null && context.Rejected.Contains(new RejectedAction(a.Type, a.TargetId))))
            return new CashResult(null, "Aksi sudah ditolak pemilik untuk target ini.");
        if (actions.Any(a => a is not null && ViolatesRule(context, a)))
            return new CashResult(null, "Aksi melanggar aturan pemilik yang masih berlaku.");
        // Penundaan yang jatuh tempo lagi sebelum target hanya merepotkan supplier tanpa menambah kas target.
        var target = context.Cash.Goal.TargetDate;
        if (actions.Any(a => a is not null && a.Type != PlanActionType.CollectInvoice && a.Date <= target))
            return new CashResult(null, $"PO harus ditunda atau dilunasi setelah tanggal target {target:yyyy-MM-dd}, supaya kas target bertambah.");
        return CashEngine.Simulate(context.Cash, actions);
    }

    /// <summary>Kas terbaik yang mungkin pada tanggal target. Dipakai untuk membuktikan bahwa target benar-benar mustahil.</summary>
    public static CashProjection BestCase(AgentContext context)
    {
        var target = context.Cash.Goal.TargetDate;
        var end = target.AddDays(CashEngine.DaysAfterTarget);
        var collections = context.Cash.Invoices.Select(i => Action(PlanActionType.CollectInvoice, i.Id, target));
        var reliefs = context.Cash.PurchaseOrders.Where(p => p.PayDate <= target).Select(p =>
        {
            var postpone = Action(PlanActionType.PostponePo, p.Id, end);
            return IsAllowed(context, postpone) ? postpone : Action(PlanActionType.PartialPayPo, p.Id, end);
        });

        var actions = collections.Concat(reliefs).Where(a => IsAllowed(context, a)).ToList();
        return Evaluate(context, actions).Projection
            ?? throw new InvalidOperationException("Kas terbaik tidak bisa dihitung.");
    }

    /// <summary>Pengaruh satu aksi terhadap kas di tanggal target, dan seberapa pasti pengaruh itu.</summary>
    public static (decimal CashImpact, CashCertainty Certainty) Impact(AgentContext context, ProposedAction action)
    {
        var before = CashEngine.Simulate(context.Cash, []).Projection!;
        var after = CashEngine.Simulate(context.Cash, [action]).Projection!;
        var isPromised = after.Days[^1].CertainAndPromisedCash != before.Days[^1].CertainAndPromisedCash;
        return (after.AtTarget.Cash - before.AtTarget.Cash, isPromised ? CashCertainty.Promised : CashCertainty.Uncertain);
    }

    /// <summary>Rentang tanggal yang diterima untuk satu invoice atau PO, atau null jika tidak ada aksi yang diizinkan.</summary>
    public static (DateOnly From, DateOnly To)? ValidDates(AgentContext context, Guid targetId)
    {
        var end = context.Cash.Goal.TargetDate.AddDays(CashEngine.DaysAfterTarget);
        // Diuji langsung ke pemeriksaan yang sama, supaya petunjuk untuk LLM tidak pernah berbeda dari aturannya.
        for (var date = context.Today; date <= end; date = date.AddDays(1))
        {
            if (Enum.GetValues<PlanActionType>().Any(type => IsAllowed(context, Action(type, targetId, date)))) return (date, end);
        }
        return null;
    }

    private static bool IsAllowed(AgentContext context, ProposedAction action) =>
        Evaluate(context, [action]).Projection is not null;

    private static ProposedAction Action(PlanActionType type, Guid targetId, DateOnly date) =>
        new() { Type = type, TargetId = targetId, Date = date };

    private static bool ViolatesRule(AgentContext context, ProposedAction action)
    {
        if (action.Type == PlanActionType.CollectInvoice)
        {
            // Pelanggan yang dilarang ditagih tidak boleh dianggap membayar selama larangan berlaku.
            var customerId = context.Cash.Invoices.FirstOrDefault(i => i.Id == action.TargetId)?.CustomerId;
            return customerId is not null && context.Rules.Any(r =>
                r.RuleType == OwnerRuleType.NoCollect && r.CustomerId == customerId && action.Date <= r.ValidUntil);
        }

        var forbidden = action.Type == PlanActionType.PostponePo ? OwnerRuleType.NoPostpone : OwnerRuleType.NoPartialPay;
        var supplierId = context.Cash.PurchaseOrders.FirstOrDefault(p => p.Id == action.TargetId)?.SupplierId;
        return supplierId is not null && context.Rules.Any(r =>
            r.RuleType == forbidden && r.SupplierId == supplierId && context.Today <= r.ValidUntil);
    }
}
