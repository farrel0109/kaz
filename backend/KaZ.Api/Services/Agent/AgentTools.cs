using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using KaZ.Api.Models;

namespace KaZ.Api.Services.Agent;

/// <param name="Reasons">Kalimat alasan untuk setiap aksi, ditulis kode dari kode alasan pilihan LLM, dengan urutan yang sama seperti Actions.</param>
public sealed record PlanDraft(
    IReadOnlyList<ProposedAction> Actions, IReadOnlyList<string> Reasons, CashProjection Projection, string Explanation, bool Infeasible);

public sealed record ToolOutcome(JsonObject Output, bool IsError = false, PlanDraft? Draft = null);

/// <summary>Enam tool agen. Semuanya hanya membaca dan menghitung; ajukan_rencana hanya menghasilkan draf.</summary>
public sealed class AgentTools(AgentContext context)
{
    private const string RemoveUseless = "Hapus aksi berpengaruh Rp0, atau untuk PO pakai tanggal di dalam tanggal_sah.";
    private const string KeepBestSeller = "Target tetap tercapai tanpa menyentuh PO barang terlaris, jadi hapus aksi itu.";
    private const string UseFix = "Langsung panggil ajukan_rencana dengan isi aksi_saran. Kode sudah menghitungnya, jadi tidak perlu simulasi lagi.";
    private readonly CodeNames _codes = new(context);

    /// <summary>Rencana terakhir dari agen yang sudah dihitung lolos, setelah diperbaiki kode jika perlu.</summary>
    private IReadOnlyList<ProposedAction>? _ready;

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

    private static string ReasonSchema => $$"""
        , "alasan": {"type": "array", "items": {"type": "string", "enum": [{{string.Join(", ", ActionReasons.Codes.Keys.Select(c => $"\"{c}\""))}}]}, "description": "Satu atau dua kode alasan yang benar menurut data. Untuk setiap aksi, simulasi_rencana memberi daftar alasan_sah. RIWAYAT_TEPAT_WAKTU hanya untuk rata-rata telat 0 hari."}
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

    public ToolOutcome OnlySubmitLeft()
    {
        const string message = "Sisa pemanggilan hanya untuk ajukan_rencana.";
        if (_ready is null) return Error(message, "Ajukan rencana terbaik yang sudah memenuhi target, atau akui lewat target_mustahil.");
        var outcome = Error(message, UseFix);
        outcome.Output["aksi_saran"] = ReadyActions(_ready);
        return outcome;
    }

    private ToolOutcome Projection()
    {
        var result = PlanPolicy.Evaluate(context, []);
        if (result.Projection is not { } projection) return Error(result.Error!, "Hentikan proses dan jelaskan masalahnya.");

        var changes = projection.Days.Where((day, i) => i == 0 || day.Cash != projection.Days[i - 1].Cash);
        var output = Describe(projection);
        output["perubahan_kas"] = new JsonArray([.. changes.Select(d =>
            new JsonObject { ["tanggal"] = Iso(d.Date), ["kas"] = d.Cash })]);
        if (context.Sent.Count > 0) output["pesan_terkirim_dihitung"] = context.Sent.Count;
        return new ToolOutcome(output);
    }

    private ToolOutcome Invoices() => List("invoice", context.Cash.Invoices
        .Where(i => i.Status == InvoiceStatus.Open)
        .Select(i => MarkSent(i.Id, new JsonObject
        {
            ["id"] = _codes.CodeOf(i.Id),
            ["pelanggan"] = _codes.CodeOf(i.CustomerId),
            ["sisa_tagihan"] = i.RemainingAmount,
            ["jatuh_tempo"] = Iso(i.DueDate),
            ["tanggal_janji"] = i.PromisedDate is { } promised ? Iso(promised) : null,
            ["rata_rata_telat_hari"] = context.Customers.Single(c => c.Id == i.CustomerId).AvgDaysLate,
            ["tanggal_sah"] = ValidDates(i.Id)
        })));

    private ToolOutcome PurchaseOrders() => List("po", context.Cash.PurchaseOrders
        .Where(p => p.Status == PurchaseOrderStatus.Open)
        .Select(p => MarkSchedule(p, MarkSent(p.Id, new JsonObject
        {
            ["id"] = _codes.CodeOf(p.Id),
            ["supplier"] = _codes.CodeOf(p.SupplierId),
            ["nominal"] = p.RemainingAmount,
            ["tanggal_bayar"] = Iso(p.PayDate),
            ["sisa_hari_stok"] = p.StockDaysLeftOn(context.Today),
            ["terlaris"] = p.IsBestSeller,
            ["sudah_dikirim"] = p.IsShipped,
            ["bisa_bayar_sebagian"] = context.Cash.PartialPaymentSupplierIds.Contains(p.SupplierId),
            ["tanggal_sah"] = ValidDates(p.Id)
        }))));

    /// <summary>Hanya ditambahkan pada PO yang punya kabar baru, jadi PO biasa tampil seperti semula.</summary>
    private static JsonObject MarkSchedule(PurchaseOrder po, JsonObject row)
    {
        if (po.PaidAmount > 0) row["sudah_dibayar"] = po.PaidAmount;
        if (!po.IsScheduleAgreed) return row;
        row["catatan"] = "jadwal bayar sudah disepakati supplier, tidak bisa diubah lagi";
        row["jadwal_bayar"] = new JsonArray([.. CashEngine.ScheduleOf(po).Select(s =>
            new JsonObject { ["tanggal"] = Iso(s.Date), ["nominal"] = s.Amount })]);
        return row;
    }

    private JsonObject MarkSent(Guid targetId, JsonObject row)
    {
        if (context.Sent.Any(s => s.TargetId == targetId)) row["catatan"] = "pesan sudah dikirim dan sudah dihitung di kas";
        return row;
    }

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
            : WithUsefulActions(Error(result.Error!, "lanjut_mencari: perbaiki aksi itu, atau pilih dari masih_bisa_dipakai."));

        var isMet = result.Projection is { TargetMet: true };
        outcome.Output["memenuhi_target"] = isMet;
        if (result.Projection is not null)
        {
            var useless = UselessActions(actions);
            var unnecessary = UnnecessaryBestSellers(actions);
            var fix = isMet && useless.Length == 0 ? PlanPolicy.FindFix(context, actions) : null;
            outcome.Output["saran"] = (isMet && unnecessary.Length > 0
                ? $"perbaiki: {KeepBestSeller} Aksi itu: {unnecessary}."
                : isMet && PlanPolicy.HasBestSellerAlternative(context, actions)
                ? "lanjut_mencari: target bisa dicapai tanpa menyentuh PO barang terlaris. Coba aksi lain dulu."
                : fix is not null
                ? $"perbaiki: {DescribeFix(fix)} {UseFix}"
                : isMet
                ? "ajukan: rencana ini sudah memenuhi target. Peringatan ditampilkan otomatis kepada pemilik."
                : "lanjut_mencari: kas target masih di bawah batas minimum.")
                + (useless.Length > 0 ? $" {RemoveUseless} Aksi itu: {useless}." : "");
            if (fix is not null) outcome.Output["aksi_saran"] = ReadyActions(fix.Actions);
            if (isMet && useless.Length == 0 && unnecessary.Length == 0) _ready = fix?.Actions ?? actions;
            outcome.Output["pengaruh_aksi"] = new JsonArray([.. actions.Select(a => DescribeImpact(actions, a))]);
        }
        outcome.Output["tanggal_sah"] = new JsonObject(actions.Select(a => a.TargetId).Distinct()
            .Select(id => KeyValuePair.Create(_codes.CodeOf(id), ValidDates(id))));
        return outcome;
    }

    private JsonObject DescribeImpact(IReadOnlyList<ProposedAction> actions, ProposedAction action)
    {
        var impact = PlanPolicy.Impact(context, action).CashImpact;
        var row = new JsonObject
        {
            ["id"] = _codes.CodeOf(action.TargetId), ["jenis"] = Code(action.Type), ["pengaruh_kas_target"] = impact,
            ["alasan_sah"] = ValidReasons(actions, action)
        };
        if (impact == 0) row["catatan"] = "tidak berguna, hapus";
        return row;
    }

    /// <summary>Aksi yang tidak mengubah kas target, misalnya "POSTPONE_PO PO_1". Kosong jika semuanya berguna.</summary>
    private string UselessActions(IEnumerable<ProposedAction> actions) => string.Join(", ", actions
        .Where(a => PlanPolicy.Impact(context, a).CashImpact == 0)
        .Select(a => $"{Code(a.Type)} {_codes.CodeOf(a.TargetId)}"));

    /// <summary>PO barang terlaris yang disentuh padahal target tercapai tanpanya.</summary>
    private string UnnecessaryBestSellers(IReadOnlyList<ProposedAction> actions) => string.Join(", ", actions
        .Where(a => PlanPolicy.IsUnnecessaryBestSeller(context, actions, a))
        .Select(a => $"{Code(a.Type)} {_codes.CodeOf(a.TargetId)}"));

    private string DescribeFix(PlanFix fix) => string.Join(" ", new[]
    {
        fix.Halved.Count > 0 ? $"PO barang terlaris cukup dibayar separuh, target tetap tercapai: {Codes(fix.Halved)}." : null,
        fix.Moved.Count > 0 ? $"Tanggal bayar baru PO membuat kas setelah target turun di bawah batas minimum, padahal tanggal lain bisa mencegahnya: {Codes(fix.Moved)}." : null
    }.OfType<string>());

    private string Codes(IEnumerable<Guid> targetIds) => string.Join(", ", targetIds.Select(_codes.CodeOf));

    /// <summary>Bentuknya sama dengan isian ajukan_rencana, termasuk kode alasan yang benar, supaya bisa dipakai apa adanya.</summary>
    private JsonArray ReadyActions(IReadOnlyList<ProposedAction> actions) => new([.. actions.Select(a => new JsonObject
    {
        ["jenis"] = Code(a.Type), ["id"] = _codes.CodeOf(a.TargetId), ["tanggal"] = Iso(a.Date),
        ["alasan"] = new JsonArray([.. ActionReasons.ValidFor(context, actions, a).Take(ActionReasons.MaxPerAction)
            .Select(r => JsonValue.Create(ActionReasons.CodeOf(r)))])
    })]);

    /// <summary>Memberi tahu aksi yang tersisa, supaya agen tidak menghabiskan langkah untuk sasaran yang tidak bisa dipakai.</summary>
    private ToolOutcome WithUsefulActions(ToolOutcome outcome)
    {
        outcome.Output["masih_bisa_dipakai"] = new JsonArray([.. PlanPolicy.UsefulActions(context).Select(a => new JsonObject
        {
            ["jenis"] = Code(a.Type), ["id"] = _codes.CodeOf(a.TargetId), ["tanggal_sah"] = ValidDates(a.TargetId)
        })]);
        return outcome;
    }

    private JsonArray ValidReasons(IReadOnlyList<ProposedAction> actions, ProposedAction action) =>
        new([.. ActionReasons.ValidFor(context, actions, action).Select(r => JsonValue.Create(ActionReasons.CodeOf(r)))]);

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
                ? WithUsefulActions(Error("Target masih bisa dicapai dengan kombinasi aksi lain.", "Jangan mengaku mustahil. Pilih dari masih_bisa_dipakai."))
                : Accept([], [], best, infeasible: true);
        }

        var result = PlanPolicy.Evaluate(context, actions);
        if (result.Projection is not { } projection) return WithUsefulActions(Error(result.Error!, "Perbaiki aksi itu, atau pilih dari masih_bisa_dipakai, lalu ajukan lagi."));
        if (UselessActions(actions) is { Length: > 0 } useless)
            return Error($"Aksi ini berpengaruh Rp0 terhadap kas target: {useless}.", RemoveUseless);
        if (!projection.TargetMet)
            return Error($"Rencana belum lolos: kas target {projection.AtTarget.Cash}, batas minimum {projection.MinimumCash}.",
                "Cari kombinasi lain. Jika semua kombinasi sudah dicoba, ajukan dengan target_mustahil true.");
        if (UnnecessaryBestSellers(actions) is { Length: > 0 } unnecessary)
            return Error($"PO barang terlaris disentuh tanpa perlu: {unnecessary}.", KeepBestSeller);
        if (PlanPolicy.FindFix(context, actions) is { } fix)
        {
            var rejected = Error(DescribeFix(fix), UseFix);
            rejected.Output["aksi_saran"] = ReadyActions(fix.Actions);
            _ready = fix.Actions;
            return rejected;
        }
        return TryDescribeReasons(arguments.GetProperty("aksi"), actions, out var reasons, out error)
            ? Accept(actions, reasons, projection, infeasible: false)
            : error;
    }

    /// <summary>Kode alasan diperiksa ke data. Satu kode yang salah membuat rencana ditolak.</summary>
    private bool TryDescribeReasons(
        JsonElement items, IReadOnlyList<ProposedAction> actions, out List<string> reasons, out ToolOutcome error)
    {
        reasons = [];
        List<string> problems = [];
        var valid = new JsonObject();
        foreach (var (item, action) in items.EnumerateArray().Zip(actions))
        {
            var target = _codes.CodeOf(action.TargetId);
            List<string> codes = item.TryGetProperty("alasan", out var value) && value.ValueKind == JsonValueKind.Array
                ? [.. value.EnumerateArray().Select(c => c.ValueKind == JsonValueKind.String ? c.GetString()! : "").Distinct()]
                : [];
            var sentences = codes.Select(c => ActionReasons.Codes.TryGetValue(c, out var reason)
                ? ActionReasons.Describe(context, actions, action, reason) : null).ToList();

            if (codes.Count is 0 or > ActionReasons.MaxPerAction) problems.Add($"{target} harus punya satu atau dua kode alasan");
            else if (sentences.Contains(null))
                problems.Add($"alasan {target} tidak benar menurut data: {string.Join(", ", codes.Where((_, i) => sentences[i] is null))}");
            else
            {
                reasons.Add(string.Join(" ", sentences));
                continue;
            }
            valid[target] = ValidReasons(actions, action);
        }

        error = Error($"Alasan belum benar: {string.Join("; ", problems)}.", "Pilih dari alasan_sah, lalu ajukan lagi dengan aksi yang sama.");
        error.Output["alasan_sah"] = valid;
        return problems.Count == 0;
    }

    private ToolOutcome Accept(
        IReadOnlyList<ProposedAction> actions, IReadOnlyList<string> reasons, CashProjection projection, bool infeasible) =>
        new(Describe(projection), Draft: new PlanDraft(
            actions, reasons, projection, PlanExplanation.Build(projection, infeasible), infeasible));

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
