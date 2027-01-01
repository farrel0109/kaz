using KaZ.Api.Models;

namespace KaZ.Api.Services;

/// <summary>Date adalah tanggal bayar invoice, tanggal bayar baru PO, atau tanggal pelunasan sisa PO.</summary>
public sealed record ProposedAction
{
    public required PlanActionType Type { get; init; }
    public required Guid TargetId { get; init; }
    public required DateOnly Date { get; init; }
}

public enum CashWarning
{
    TargetBelowMinimum,
    LowestBelowMinimum,
    NoReserve,
    DependsOnUncertainCash
}

public sealed record CashData(
    CashGoal Goal,
    IReadOnlyList<CashEntry> Entries,
    IReadOnlyList<Invoice> Invoices,
    IReadOnlyList<PurchaseOrder> PurchaseOrders,
    IReadOnlySet<Guid> PartialPaymentSupplierIds)
{
    /// <summary>Tanggal menurut jam server di zona waktu usaha. Null untuk demo.</summary>
    public DateOnly? ClockToday { get; init; }

    /// <summary>
    /// Satu-satunya sumber "hari ini" untuk mesin kas, agen, form, dan pembayaran.
    /// Demo memakai tanggal catatan kas nyata terakhir, supaya hasilnya tidak berubah setiap hari. Null jika catatannya belum ada.
    /// </summary>
    public DateOnly? Today => ClockToday ?? Entries.Where(e => !e.IsForecast).Max(e => (DateOnly?)e.EntryDate);
}

/// <summary>Cash menghitung semua arus. Dua angka lain hanya memakai arus dengan kepastian yang disebut.</summary>
public sealed record DailyCash(DateOnly Date, decimal Cash, decimal CertainCash, decimal CertainAndPromisedCash);

public sealed record CashProjection(
    decimal MinimumCash,
    bool TargetMet,
    DailyCash AtTarget,
    DailyCash Lowest,
    IReadOnlyList<CashWarning> Warnings,
    IReadOnlyList<DailyCash> Days);

public sealed record CashResult(CashProjection? Projection, string? Error);

/// <summary>Mesin kas: perhitungan murni tanpa database dan tanpa LLM.</summary>
public static class CashEngine
{
    public const int DaysAfterTarget = 30;

    private sealed record Flow(DateOnly Date, decimal Amount, CashCertainty Certainty);

    /// <summary>Tanpa aksi, hasilnya adalah proyeksi kas saat ini.</summary>
    public static CashResult Simulate(CashData data, IReadOnlyList<ProposedAction> actions)
    {
        if (data.Today is not { } start) return Reject("Belum ada catatan kas nyata sebagai saldo awal.");
        var end = data.Goal.TargetDate.AddDays(DaysAfterTarget);
        if (data.Goal.TargetDate < start) return Reject("Tanggal target sudah lewat.");
        if (actions.Any(a => a is null)) return Reject("Aksi tidak boleh kosong.");
        if (actions.DistinctBy(a => a.TargetId).Count() != actions.Count)
            return Reject("Satu invoice atau PO hanya boleh punya satu aksi.");

        var flows = BaseFlows(data, start);
        foreach (var action in actions)
        {
            if (action.Date < start || action.Date > end)
                return Reject($"Tanggal aksi harus antara {start:yyyy-MM-dd} dan {end:yyyy-MM-dd}.");

            var error = action.Type switch
            {
                PlanActionType.CollectInvoice => AddCollection(data, action, flows),
                PlanActionType.PostponePo or PlanActionType.PartialPayPo => AddRelief(data, action, start, flows),
                _ => "Jenis aksi tidak dikenal."
            };
            if (error is not null) return Reject(error);
        }

        return new CashResult(Project(data.Goal, flows, start, end), null);
    }

    /// <summary>Bagian yang dibayar sesuai jadwal semula saat PO dibayar separuh.</summary>
    public static decimal FirstHalf(decimal amount) => Math.Round(amount / 2, 2);

    /// <summary>
    /// Bagian yang dibayar belakangan jika PO ini dibayar separuh. Uang yang sudah dibayar menutup bagian pertama lebih dulu,
    /// jadi pembayaran sebagian tidak membuat sisanya dibagi dua lagi.
    /// </summary>
    public static decimal SecondHalf(PurchaseOrder po) => Math.Min(po.RemainingAmount, po.Amount - FirstHalf(po.Amount));

    /// <summary>Sisa bayar PO menurut jadwal yang berlaku, satu atau dua tanggal.</summary>
    public static IReadOnlyList<(DateOnly Date, decimal Amount)> ScheduleOf(PurchaseOrder po)
    {
        if (po.Status != PurchaseOrderStatus.Open) return [];
        if (po.RemainderPayDate is not { } second) return [(po.PayDate, po.RemainingAmount)];
        var later = SecondHalf(po);
        return po.RemainingAmount == later ? [(second, later)] : [(po.PayDate, po.RemainingAmount - later), (second, later)];
    }

    private static CashResult Reject(string error) => new(null, error);

    private static List<Flow> BaseFlows(CashData data, DateOnly start)
    {
        // Di demo, perkiraan sebelum tanggal mulai diabaikan karena sudah digantikan catatan kas nyata.
        // Di usaha nyata, pemilik belum menjawab apakah itu terjadi. Kas keluar tetap dihitung, kas masuk tidak, supaya kas tidak terlihat lebih besar.
        // Pengeluaran selalu dianggap pasti, supaya kas pasti tidak terlihat lebih besar dari kenyataan.
        var entries = data.Entries
            .Where(e => !e.IsForecast || e.EntryDate >= start || (data.ClockToday is not null && e.Direction == CashDirection.Out))
            .Select(e => e.Direction == CashDirection.In
                ? new Flow(Later(e.EntryDate, start), e.Amount, e.IsForecast ? e.Certainty : CashCertainty.Certain)
                : new Flow(Later(e.EntryDate, start), -e.Amount, CashCertainty.Certain));

        var purchaseOrders = data.PurchaseOrders
            .SelectMany(ScheduleOf)
            .Select(p => new Flow(Later(p.Date, start), -p.Amount, CashCertainty.Certain));

        return [.. entries, .. purchaseOrders];
    }

    private static string? AddCollection(CashData data, ProposedAction action, List<Flow> flows)
    {
        var invoice = data.Invoices.FirstOrDefault(i => i.Id == action.TargetId);
        if (invoice is null) return "Invoice tidak ditemukan.";
        if (invoice.Status != InvoiceStatus.Open) return "Invoice sudah lunas.";
        if (action.Date < invoice.PromisedDate)
            return $"Pelanggan baru berjanji membayar pada {invoice.PromisedDate:yyyy-MM-dd}.";

        // Janji yang sudah lewat tanpa pembayaran bukan janji untuk tanggal yang baru.
        var certainty = invoice.PromisedDate >= data.Today ? CashCertainty.Promised : CashCertainty.Uncertain;
        flows.Add(new Flow(action.Date, invoice.RemainingAmount, certainty));
        return null;
    }

    private static string? AddRelief(CashData data, ProposedAction action, DateOnly start, List<Flow> flows)
    {
        var po = data.PurchaseOrders.FirstOrDefault(p => p.Id == action.TargetId);
        if (po is null) return "PO tidak ditemukan.";
        if (po.Status != PurchaseOrderStatus.Open) return "PO sudah dibayar.";
        if (po.IsShipped) return "PO yang sudah dikirim tidak bisa ditunda atau dibayar separuh.";
        if (po.IsScheduleAgreed) return "Jadwal bayar PO ini sudah disepakati dengan supplier.";

        var dueDate = Later(po.PayDate, start);
        if (action.Date <= dueDate) return "Tanggal baru harus setelah tanggal bayar PO.";

        var deferred = po.RemainingAmount;
        if (action.Type == PlanActionType.PartialPayPo)
        {
            if (!data.PartialPaymentSupplierIds.Contains(po.SupplierId))
                return "Supplier PO ini tidak menerima pembayaran sebagian.";
            deferred = SecondHalf(po);
        }

        // Keringanan belum disetujui supplier, jadi kas pasti tetap memakai jadwal bayar semula.
        flows.Add(new Flow(dueDate, deferred, CashCertainty.Uncertain));
        flows.Add(new Flow(action.Date, -deferred, CashCertainty.Uncertain));
        return null;
    }

    private static CashProjection Project(CashGoal goal, List<Flow> flows, DateOnly start, DateOnly end)
    {
        var flowsByDate = flows.ToLookup(f => f.Date);
        var days = new List<DailyCash>();
        decimal cash = 0, certain = 0, promised = 0;
        for (var date = start; date <= end; date = date.AddDays(1))
        {
            foreach (var flow in flowsByDate[date])
            {
                cash += flow.Amount;
                if (flow.Certainty == CashCertainty.Certain) certain += flow.Amount;
                if (flow.Certainty == CashCertainty.Promised) promised += flow.Amount;
            }
            days.Add(new DailyCash(date, cash, certain, certain + promised));
        }

        var atTarget = days.Single(d => d.Date == goal.TargetDate);
        var lowest = days.MinBy(d => d.Cash)!;
        var targetMet = atTarget.Cash >= goal.MinimumCash;

        var warnings = new List<CashWarning>();
        if (!targetMet) warnings.Add(CashWarning.TargetBelowMinimum);
        if (lowest.Cash < goal.MinimumCash) warnings.Add(CashWarning.LowestBelowMinimum);
        if (atTarget.Cash == 0 || lowest.Cash == 0) warnings.Add(CashWarning.NoReserve);
        if (targetMet && atTarget.CertainCash < goal.MinimumCash) warnings.Add(CashWarning.DependsOnUncertainCash);

        return new CashProjection(goal.MinimumCash, targetMet, atTarget, lowest, warnings, days);
    }

    private static DateOnly Later(DateOnly a, DateOnly b) => a > b ? a : b;
}
