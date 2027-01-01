using KaZ.Api.Models;

namespace KaZ.Api.Services.Agent;

public sealed record RejectedAction(PlanActionType Type, Guid TargetId);

/// <param name="SentOn">Hari pesannya dikirim, menurut zona usaha.</param>
public sealed record SentAction(Guid ActionId, ProposedAction Action, DateOnly SentOn);

/// <param name="Rejected">Aksi yang sudah ditolak pemilik atau supplier untuk target kas ini, dengan atau tanpa aturan.</param>
public sealed record AgentContext(
    CashData Cash, IReadOnlyList<Customer> Customers, IReadOnlyList<Supplier> Suppliers, IReadOnlyList<OwnerRule> Rules,
    IReadOnlySet<RejectedAction> Rejected)
{
    /// <summary>Tanggal mulai proyeksi. AgentRepository tidak membuat context jika tanggalnya belum ada.</summary>
    public DateOnly Today => Cash.Today!.Value;

    /// <summary>Aksi yang pesannya sudah dikirim. Rencana berikutnya dihitung di atas aksi ini, bukan mengulanginya.</summary>
    public IReadOnlyList<ProposedAction> Sent { get; init; } = [];

    /// <summary>Id aksi di balik Sent. Aksi terkirim yang tidak ada di sini tidak dihitung lagi.</summary>
    public IReadOnlySet<Guid> SentIds { get; init; } = new HashSet<Guid>();

    /// <summary>Versi terakhir yang dijalankan untuk target ini. 0 jika belum ada.</summary>
    public int ExecutedVersion { get; init; }
}

/// <summary>Pemeriksaan backend yang tidak bergantung pada LLM: aturan pemilik, lalu simulasi mesin kas.</summary>
public static class PlanPolicy
{
    public static CashResult Evaluate(AgentContext context, IReadOnlyList<ProposedAction> actions)
    {
        if (actions.Any(a => a is not null && context.Rejected.Contains(new RejectedAction(a.Type, a.TargetId))))
            return new CashResult(null, "Aksi sudah ditolak pemilik atau supplier untuk target ini.");
        if (actions.Any(a => a is not null && ViolatesRule(context, a)))
            return new CashResult(null, "Aksi melanggar aturan pemilik yang masih berlaku.");
        if (actions.Any(a => a is not null && context.Sent.Any(s => s.TargetId == a.TargetId)))
            return new CashResult(null, "Pesan untuk invoice atau PO ini sudah dikirim dan sudah dihitung di kas.");
        if (actions.Any(a => a is { Type: PlanActionType.PartialPayPo }
            && context.Cash.PurchaseOrders.Any(p => p.Id == a.TargetId && p.PaidAmount >= CashEngine.FirstHalf(p.Amount))))
            return new CashResult(null, "Separuh PO ini sudah dibayar. Sisanya hanya bisa ditunda.");
        return Simulate(context, actions);
    }

    /// <summary>Kas dengan pesan yang sudah dikirim ditambah aksi ini. Untuk sasaran yang sama, aksi ini yang dipakai.</summary>
    public static CashResult Simulate(AgentContext context, IReadOnlyList<ProposedAction> actions) =>
        CashEngine.Simulate(context.Cash, [.. SentExcept(context, actions), .. actions]);

    /// <summary>
    /// Aksi terkirim menurut data terbaru: tagihan memakai tanggal janji pelanggan, dan yang tidak mungkin lagi masuk hitungan dibuang.
    /// </summary>
    public static IReadOnlyList<SentAction> StillExpected(CashData cash, IEnumerable<SentAction> sent) =>
        [.. sent.Select(s => cash.Invoices.FirstOrDefault(i => i.Id == s.Action.TargetId)?.PromisedDate is { } promised
                // Tagihan yang dikirim lagi setelah janjinya lewat memakai perkiraan yang baru.
                && !(promised < cash.Today && s.SentOn > promised) ? s with { Action = s.Action with { Date = promised } } : s)
            .Where(s => CashEngine.Simulate(cash, [s.Action]).Projection is not null)];

    private static IEnumerable<ProposedAction> SentExcept(AgentContext context, IReadOnlyList<ProposedAction> actions) =>
        context.Sent.Where(s => actions.All(a => a?.TargetId != s.TargetId));

    /// <summary>Kas terbaik yang mungkin pada tanggal target. Dipakai untuk membuktikan bahwa target benar-benar mustahil.</summary>
    public static CashProjection BestCase(AgentContext context, bool keepBestSellers = false)
    {
        var target = context.Cash.Goal.TargetDate;
        var end = target.AddDays(CashEngine.DaysAfterTarget);
        var collections = context.Cash.Invoices.Select(i => Action(PlanActionType.CollectInvoice, i.Id, target));
        var reliefs = context.Cash.PurchaseOrders
            .Where(p => p.PayDate <= target && !(keepBestSellers && p.IsBestSeller)).Select(p =>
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
        var others = SentExcept(context, [action]).ToList();
        var before = CashEngine.Simulate(context.Cash, others).Projection!;
        var after = CashEngine.Simulate(context.Cash, [.. others, action]).Projection!;
        var isPromised = after.Days[^1].CertainAndPromisedCash != before.Days[^1].CertainAndPromisedCash;
        return (after.AtTarget.Cash - before.AtTarget.Cash, isPromised ? CashCertainty.Promised : CashCertainty.Uncertain);
    }

    /// <summary>True jika target tetap tercapai tanpa aksi ini, selama semua aksi lain tetap berjalan.</summary>
    public static bool IsOptional(AgentContext context, IReadOnlyList<ProposedAction> actions, ProposedAction action) =>
        Simulate(context, [.. actions.Where(a => a != action)]).Projection is { TargetMet: true };

    /// <summary>True jika rencana menyentuh PO barang terlaris padahal kombinasi lain bisa mencapai target.</summary>
    public static bool HasBestSellerAlternative(AgentContext context, IReadOnlyList<ProposedAction> actions) =>
        actions.Any(a => context.Cash.PurchaseOrders.Any(p => p.Id == a.TargetId && p.IsBestSeller))
            && BestCase(context, keepBestSellers: true).TargetMet;

    /// <summary>True jika aksi menunda atau membayar separuh PO barang terlaris padahal target tercapai tanpanya.</summary>
    public static bool IsUnnecessaryBestSeller(
        AgentContext context, IReadOnlyList<ProposedAction> actions, ProposedAction action) =>
        context.Cash.PurchaseOrders.Any(p => p.Id == action.TargetId && p.IsBestSeller) && IsOptional(context, actions, action);

    /// <summary>Rentang tanggal yang diterima untuk satu invoice atau PO, atau null jika tidak ada aksi yang diizinkan.</summary>
    public static (DateOnly From, DateOnly To)? ValidDates(AgentContext context, Guid targetId)
    {
        var target = context.Cash.Goal.TargetDate;
        var end = target.AddDays(CashEngine.DaysAfterTarget);
        // PO yang dibayar lagi sebelum target hanya merepotkan supplier tanpa menambah kas target.
        var start = context.Cash.PurchaseOrders.Any(p => p.Id == targetId) ? target.AddDays(1) : context.Today;
        // Diuji langsung ke pemeriksaan yang sama, supaya petunjuk untuk LLM tidak pernah berbeda dari aturannya.
        for (var date = start; date <= end; date = date.AddDays(1))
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
