using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using KaZ.Api.Models;

namespace KaZ.Api.Services.Agent;

/// <param name="Reasons">Alasan LLM untuk setiap aksi, dengan urutan yang sama seperti Actions.</param>
public sealed record PlanDraft(
    IReadOnlyList<ProposedAction> Actions, IReadOnlyList<string> Reasons, CashProjection Projection, string Explanation, bool Infeasible);

public sealed record ToolOutcome(JsonObject Output, bool IsError = false, PlanDraft? Draft = null);

/// <summary>Enam tool agen. Semuanya hanya membaca dan menghitung; ajukan_rencana hanya menghasilkan draf.</summary>
public sealed class AgentTools(AgentContext context)
{
    private const string RemoveUseless = "Hapus aksi berpengaruh Rp0, atau untuk PO pakai tanggal di dalam tanggal_sah.";
    private readonly CodeNames _codes = new(context);

    public const string SubmitName = "ajukan_rencana";

    public static readonly IReadOnlyList<LlmTool> Definitions =
    [
        new("proyeksi_kas", "Menghitung kas harian tanpa tindakan sampai 30 hari setelah target.", Schema("{}")),
        new("cari_piutang", "Mengambil invoice yang belum lunas, tanggal janji, rata-rata keterlambatan pelanggan, dan tanggal_sah. Null berarti tidak boleh ditagih.", Schema("{}")),
        new("cari_po", "Mengambil PO yang belum dibayar, status kirim, sisa hari stok, apakah supplier menerima bayar sebagian, dan tanggal_sah.", Schema("{}")),
        new("baca_aturan_pemilik", "Mengambil larangan pemilik yang masih berlaku dan aksi yang sudah ditolak untuk target ini.", Schema("{}")),
        new("simulasi_rencana", "Menghitung kas jika beberapa aksi dijalankan. Tidak menyimpan apa pun.",
            Schema($$"""{"aksi": {{ActionsSchema()}} }""", "aksi")),
        new(SubmitName,
            "Mengajukan rencana kepada pemilik. Backend menghitung ulang dan menolak rencana yang belum mencapai target. "
            + "Isi target_mustahil true dan aksi kosong hanya jika tidak ada kombinasi aksi yang mencapai target.",
            Schema($$"""
                {"aksi": {{ActionsSchema(ReasonSchema, ", \"alasan\"")}},
                 "target_mustahil": {"type": "boolean"} }
                """, "aksi", "target_mustahil"))
    ];

    private const string ReasonSchema = """
        , "alasan": {"type": "string", "description": "Satu kalimat bahasa Indonesia untuk pemilik: mengapa invoice atau PO ini yang dipilih, misalnya riwayat telat, sisa stok, atau barang terlaris. Jangan menulis angka, tanggal, atau penilaian kas cukup maupun kurang."}
        """;

    private static string ActionsSchema(string extraProperty = "", string extraRequired = "") => $$"""
        {"type": "array", "items": {"type": "object", "properties": {
          "jenis": {"type": "string", "enum": ["COLLECT_INVOICE", "POSTPONE_PO", "PARTIAL_PAY_PO"], "description": "Tagih invoice, tunda seluruh PO, atau bayar separuh PO sekarang dan sisanya nanti."},
          "id": {"type": "string", "description": "Kode invoice atau PO, misalnya INV_1 atau PO_1."},
          "tanggal": {"type": "string", "description": "YYYY-MM-DD. Perkiraan invoice dibayar, tanggal bayar baru PO, atau tanggal pelunasan sisa PO."}{{extraProperty}} },
          "required": ["jenis", "id", "tanggal"{{extraRequired}}]} }
        """;

    /// <summary>Tool yang tersisa saat jatah pemanggilan hampir habis, supaya agen selalu sempat menutup prosesnya.</summary>
    public static readonly IReadOnlyList<LlmTool> FinalDefinitions = [.. Definitions.Where(t => t.Name == SubmitName)];

    public string Mask(string text) => _codes.Mask(text);

    public ToolOutcome Execute(string name, JsonElement arguments) => name switch
    {
        "proyeksi_kas" => Projection(),
        "cari_piutang" => Invoices(),
        "cari_po" => PurchaseOrders(),
        "baca_aturan_pemilik" => Rules(),
        "simulasi_rencana" => Simulate(arguments),
        SubmitName => Submit(arguments),
        _ => Error("Tool tidak dikenal.", $"Pakai salah satu: {string.Join(", ", Definitions.Select(t => t.Name))}.")
    };

    public static ToolOutcome OnlySubmitLeft() => Error(
        "Sisa pemanggilan hanya untuk ajukan_rencana.",
        "Ajukan rencana terbaik yang sudah memenuhi target, atau akui lewat target_mustahil.");

    private ToolOutcome Projection()
    {
        var result = PlanPolicy.Evaluate(context, []);
        if (result.Projection is not { } projection) return Error(result.Error!, "Hentikan proses dan jelaskan masalahnya.");

        var changes = projection.Days.Where((day, i) => i == 0 || day.Cash != projection.Days[i - 1].Cash);
        var output = Describe(projection);
        output["perubahan_kas"] = new JsonArray([.. changes.Select(d =>
            new JsonObject { ["tanggal"] = Iso(d.Date), ["kas"] = d.Cash })]);
        return new ToolOutcome(output);
    }

    private ToolOutcome Invoices() => List("invoice", context.Cash.Invoices
        .Where(i => i.Status == InvoiceStatus.Open)
        .Select(i => new JsonObject
        {
            ["id"] = _codes.CodeOf(i.Id),
            ["pelanggan"] = _codes.CodeOf(i.CustomerId),
            ["sisa_tagihan"] = i.Amount - i.PaidAmount,
            ["jatuh_tempo"] = Iso(i.DueDate),
            ["tanggal_janji"] = i.PromisedDate is { } promised ? Iso(promised) : null,
            ["rata_rata_telat_hari"] = context.Customers.Single(c => c.Id == i.CustomerId).AvgDaysLate,
            ["tanggal_sah"] = ValidDates(i.Id)
        }));

    private ToolOutcome PurchaseOrders() => List("po", context.Cash.PurchaseOrders
        .Where(p => p.Status == PurchaseOrderStatus.Open)
        .Select(p => new JsonObject
        {
            ["id"] = _codes.CodeOf(p.Id),
            ["supplier"] = _codes.CodeOf(p.SupplierId),
            ["nominal"] = p.Amount,
            ["tanggal_bayar"] = Iso(p.PayDate),
            ["sisa_hari_stok"] = p.StockDaysLeft,
            ["terlaris"] = p.IsBestSeller,
            ["sudah_dikirim"] = p.IsShipped,
            ["bisa_bayar_sebagian"] = context.Cash.PartialPaymentSupplierIds.Contains(p.SupplierId),
            ["tanggal_sah"] = ValidDates(p.Id)
        }));

    private ToolOutcome Rules()
    {
        var outcome = List("aturan", ActiveRules());
        outcome.Output["aksi_ditolak"] = new JsonArray([.. context.Rejected.Select(r => new JsonObject
        {
            ["jenis"] = Code(r.Type),
            ["id"] = _codes.CodeOf(r.TargetId)
        })]);
        return outcome;
    }

    private IEnumerable<JsonObject> ActiveRules() => context.Rules
        .Where(r => r.ValidUntil >= context.Today)
        .Select(r => new JsonObject
        {
            ["larangan"] = r.RuleType switch
            {
                OwnerRuleType.NoCollect => "jangan ditagih",
                OwnerRuleType.NoPostpone => "PO jangan ditunda",
                _ => "PO jangan dibayar sebagian"
            },
            ["untuk"] = _codes.CodeOf((r.CustomerId ?? r.SupplierId)!.Value),
            ["berlaku_sampai"] = Iso(r.ValidUntil),
            ["alasan"] = Mask(r.Reason)
        });

    private ToolOutcome Simulate(JsonElement arguments)
    {
        if (!TryReadActions(arguments, out var actions, out var error))
        {
            error.Output["memenuhi_target"] = false;
            return error;
        }
        var result = PlanPolicy.Evaluate(context, actions);
        var outcome = result.Projection is { } projection
            ? new ToolOutcome(Describe(projection))
            : Error(result.Error!, "lanjut_mencari: perbaiki atau ganti aksi itu.");

        var isMet = result.Projection is { TargetMet: true };
        outcome.Output["memenuhi_target"] = isMet;
        if (result.Projection is not null)
        {
            var useless = UselessActions(actions);
            outcome.Output["saran"] = (isMet
                ? "ajukan: rencana ini sudah memenuhi target. Peringatan ditampilkan otomatis kepada pemilik."
                : "lanjut_mencari: kas target masih di bawah batas minimum.")
                + (useless.Length > 0 ? $" {RemoveUseless} Aksi itu: {useless}." : "");
            outcome.Output["pengaruh_aksi"] = new JsonArray([.. actions.Select(DescribeImpact)]);
        }
        outcome.Output["tanggal_sah"] = new JsonObject(actions.Select(a => a.TargetId).Distinct()
            .Select(id => KeyValuePair.Create(_codes.CodeOf(id), ValidDates(id))));
        return outcome;
    }

    private JsonObject DescribeImpact(ProposedAction action)
    {
        var impact = PlanPolicy.Impact(context, action).CashImpact;
        var row = new JsonObject
        {
            ["id"] = _codes.CodeOf(action.TargetId), ["jenis"] = Code(action.Type), ["pengaruh_kas_target"] = impact
        };
        if (impact == 0) row["catatan"] = "tidak berguna, hapus";
        return row;
    }

    /// <summary>Aksi yang tidak mengubah kas target, misalnya "POSTPONE_PO PO_1". Kosong jika semuanya berguna.</summary>
    private string UselessActions(IEnumerable<ProposedAction> actions) => string.Join(", ", actions
        .Where(a => PlanPolicy.Impact(context, a).CashImpact == 0)
        .Select(a => $"{Code(a.Type)} {_codes.CodeOf(a.TargetId)}"));

    private static string Code(PlanActionType type) => JsonNamingPolicy.SnakeCaseUpper.ConvertName(type.ToString());

    private JsonNode? ValidDates(Guid targetId) => PlanPolicy.ValidDates(context, targetId) is { } dates
        ? new JsonObject { ["dari"] = Iso(dates.From), ["sampai"] = Iso(dates.To) }
        : null;

    private ToolOutcome Submit(JsonElement arguments)
    {
        if (!TryReadActions(arguments, out var actions, out var error)) return error;
        var infeasible = arguments.TryGetProperty("target_mustahil", out var flag) && flag.ValueKind == JsonValueKind.True;
        if (infeasible)
        {
            var best = PlanPolicy.BestCase(context);
            return best.TargetMet
                ? Error("Target masih bisa dicapai dengan kombinasi aksi lain.", "Jangan mengaku mustahil. Coba aksi atau tanggal lain yang belum dicoba.")
                : Accept([], [], best, infeasible: true);
        }

        List<string> reasons = [.. arguments.GetProperty("aksi").EnumerateArray().Select(a => ReadString(a, "alasan"))];
        if (reasons.Select(PlanExplanation.ValidateReason).FirstOrDefault(e => e is not null) is { } invalid)
            return Error(invalid, "Tulis ulang alasan itu, lalu ajukan lagi dengan aksi yang sama.");

        var result = PlanPolicy.Evaluate(context, actions);
        if (result.Projection is not { } projection) return Error(result.Error!, "Perbaiki atau ganti aksi itu, lalu ajukan lagi.");
        if (UselessActions(actions) is { Length: > 0 } useless)
            return Error($"Aksi ini berpengaruh Rp0 terhadap kas target: {useless}.", RemoveUseless);
        return projection.TargetMet
            ? Accept(actions, reasons, projection, infeasible: false)
            : Error($"Rencana belum lolos: kas target {projection.AtTarget.Cash}, batas minimum {projection.MinimumCash}.",
                "Cari kombinasi lain. Jika semua kombinasi sudah dicoba, ajukan dengan target_mustahil true.");
    }

    private ToolOutcome Accept(
        IReadOnlyList<ProposedAction> actions, IReadOnlyList<string> reasons, CashProjection projection, bool infeasible) =>
        new(Describe(projection), Draft: new PlanDraft(
            actions, [.. reasons.Select(r => _codes.Unmask(r.Trim()))], projection, PlanExplanation.Build(projection, infeasible), infeasible));

    private bool TryReadActions(JsonElement arguments, out List<ProposedAction> actions, out ToolOutcome error)
    {
        actions = [];
        error = Error("Daftar aksi tidak valid.", "Kirim aksi sebagai daftar berisi jenis, id, dan tanggal YYYY-MM-DD.");
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty("aksi", out var items) || items.ValueKind != JsonValueKind.Array) return false;

        foreach (var item in items.EnumerateArray())
        {
            PlanActionType? type = ReadString(item, "jenis") switch
            {
                "COLLECT_INVOICE" => PlanActionType.CollectInvoice,
                "POSTPONE_PO" => PlanActionType.PostponePo,
                "PARTIAL_PAY_PO" => PlanActionType.PartialPayPo,
                _ => null
            };
            if (type is null || !DateOnly.TryParseExact(ReadString(item, "tanggal"), "yyyy-MM-dd", out var date)) return false;

            var code = ReadString(item, "id");
            if (_codes.IdOf(code) is not { } id)
            {
                error = Error($"ID {code} tidak ada.", "Ambil ID yang benar dari cari_piutang atau cari_po.");
                return false;
            }
            actions.Add(new ProposedAction { Type = type.Value, TargetId = id, Date = date });
        }
        return true;
    }

    private static string ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static JsonObject Describe(CashProjection projection) => new()
    {
        ["status"] = projection.Warnings.Count == 0 ? "success" : "warning",
        ["memenuhi_target"] = projection.TargetMet,
        ["kas_target"] = projection.AtTarget.Cash,
        ["kas_pasti_target"] = projection.AtTarget.CertainCash,
        ["batas_minimum"] = projection.MinimumCash,
        ["kas_terendah"] = projection.Lowest.Cash,
        ["tanggal_terendah"] = Iso(projection.Lowest.Date),
        ["peringatan"] = new JsonArray([.. projection.Warnings.Select(w => JsonValue.Create(w switch
        {
            CashWarning.TargetBelowMinimum => "kas target di bawah batas minimum",
            CashWarning.LowestBelowMinimum => "kas terendah di bawah batas minimum",
            CashWarning.NoReserve => "tanpa cadangan",
            _ => "bergantung pada kas yang belum pasti"
        }))])
    };

    private static ToolOutcome List(string key, IEnumerable<JsonObject> rows)
    {
        var items = new JsonArray([.. rows]);
        return new ToolOutcome(new JsonObject { ["status"] = "success", ["jumlah"] = items.Count, [key] = items });
    }

    private static ToolOutcome Error(string message, string suggestion) =>
        new(new JsonObject { ["status"] = "error", ["masalah"] = message, ["saran"] = suggestion }, IsError: true);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static JsonObject Schema(string properties, params string[] required)
    {
        var schema = new JsonObject { ["type"] = "object", ["properties"] = JsonNode.Parse(properties) };
        if (required.Length > 0) schema["required"] = new JsonArray([.. required.Select(r => JsonValue.Create(r))]);
        return schema;
    }
}
