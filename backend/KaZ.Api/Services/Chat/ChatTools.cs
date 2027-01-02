using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using KaZ.Api.Contracts;
using KaZ.Api.Models;
using KaZ.Api.Repositories;
using KaZ.Api.Services.Agent;

namespace KaZ.Api.Services.Chat;

/// <param name="Text">Ringkasan dari kode, dengan nama asli. Dipakai jika jawaban LLM tidak lolos pemeriksaan.</param>
/// <param name="Final">Diisi jika jawabannya sudah lengkap dari kode, jadi LLM tidak menulis apa pun.</param>
public sealed record ChatToolResult(JsonObject Output, string? Text = null, ChatReply? Final = null, bool IsError = false);

/// <summary>
/// Tool Tanya KaZ. Kelas ini hanya menerima data yang sudah dibaca, jadi tidak ada jalan ke database, ApprovalService, atau PaymentService.
/// Tidak ada tool untuk menyetujui, membayar, menghapus, mengubah data, atau mengirim pesan.
/// </summary>
public sealed class ChatTools(AgentContext context, PlanResponse? plan, IReadOnlyList<CustomerReplyText> replies, bool isDemo)
{
    private const int MaxSimulatedChanges = 10;
    private const int MaxReplyLength = 300;
    private const string NoChange = "Ini hanya simulasi. Data Anda tidak berubah.";

    public static readonly string Introduction = "Saya Tanya KaZ. Saya bisa menjelaskan kas, tagihan pelanggan, PO, dan alasan di rencana, menghitung \"bagaimana kalau\" "
        + "tanpa mengubah data, dan menyiapkan usulan aturan untuk Anda simpan sendiri. Saya tidak bisa menyetujui aksi, mencatat pembayaran, mengubah data, atau mengirim pesan.";

    public CodeNames Codes { get; } = new(context);

    public static readonly IReadOnlyList<LlmTool> Definitions =
    [
        new("lihat_kas", "Kas sekarang, kas pada tanggal target dengan dan tanpa rencana, kas terendah, kekurangan, serta perkiraan kas masuk dan keluar.",
            Schema("""{"tanggal": {"type": "string", "description": "YYYY-MM-DD. Isi jika pemilik bertanya kas pada tanggal tertentu."}}""")),
        new("lihat_tagihan", "Tagihan pelanggan yang belum lunas: nominal, jatuh tempo, hari terlambat, janji bayar, balasan pelanggan, dan jumlahnya.", Schema("{}")),
        new("lihat_po", "PO ke supplier yang belum dibayar: nominal, tanggal bayar, sisa stok, barang terlaris, dan jumlahnya.", Schema("{}")),
        new("lihat_rencana", "Rencana terbaru: aksi, alasan setiap aksi, pengaruhnya ke kas, status keputusan pemilik, dan aturan yang berlaku.", Schema("{}")),
        new("simulasi", "Menghitung kas untuk pertanyaan \"bagaimana kalau\". Tidak menyimpan apa pun. Ambil id dari lihat_tagihan atau lihat_po lebih dulu.",
            Schema("""
                {"mulai_dari": {"type": "string", "enum": ["RENCANA_SEKARANG", "TANPA_RENCANA"], "description": "Dasar hitungan. Pakai RENCANA_SEKARANG jika pemilik tidak menyebutnya."},
                 "aksi": {"type": "array", "description": "Tagihan dibayar pada suatu tanggal, atau PO ditunda atau dibayar separuh.", "items": {"type": "object", "properties": {
                   "jenis": {"type": "string", "enum": ["COLLECT_INVOICE", "POSTPONE_PO", "PARTIAL_PAY_PO"]},
                   "id": {"type": "string", "description": "Misalnya INV_1 atau PO_1."}, "tanggal": {"type": "string", "description": "YYYY-MM-DD"}}, "required": ["jenis", "id", "tanggal"]}},
                 "batalkan": {"type": "array", "description": "Id tagihan atau PO yang aksinya tidak jadi, misalnya pelanggan tidak membayar.", "items": {"type": "string"}},
                 "kas_tambahan": {"type": "array", "description": "Uang masuk atau keluar di luar data.", "items": {"type": "object", "properties": {
                   "arah": {"type": "string", "enum": ["MASUK", "KELUAR"]}, "nominal": {"type": "number", "description": "Rupiah penuh, misalnya 2000000"},
                   "tanggal": {"type": "string", "description": "YYYY-MM-DD"}}, "required": ["arah", "nominal", "tanggal"]}}}
                """, "mulai_dari")),
        new("usulkan_aturan", "Menyiapkan usulan aturan dari arahan pemilik, misalnya jangan tagih satu pelanggan. Aturan baru berlaku setelah pemilik menyimpannya sendiri.",
            Schema("""
                {"pihak": {"type": "string", "description": "Kode pelanggan atau supplier di pertanyaan, misalnya PELANGGAN_1 atau SUPPLIER_1."},
                 "larangan": {"type": "string", "enum": ["NO_COLLECT", "NO_POSTPONE", "NO_PARTIAL_PAY"], "description": "Jangan tagih pelanggan, jangan tunda PO, atau jangan bayar separuh PO."},
                 "berlaku_sampai": {"type": "string", "description": "YYYY-MM-DD. Kosongkan jika pemilik tidak menyebut waktu."}}
                """, "pihak", "larangan")),
        new("arahkan_ke_tombol", "Dipakai jika pemilik meminta sesuatu yang mengubah data. Kamu tidak bisa melakukannya, jadi pemilik diarahkan ke tombolnya.",
            Schema($$$"""{"permintaan": {"type": "string", "enum": [{{{string.Join(", ", Enum.GetNames<ChatButton>().Select(n => $"\"{JsonNamingPolicy.SnakeCaseUpper.ConvertName(n)}\""))}}}]}}""", "permintaan")),
        new("perkenalan", "Dipakai untuk sapaan dan pertanyaan tentang apa yang bisa kamu lakukan.", Schema("{}"))
    ];

    /// <summary>Nama sumber untuk pemilik, ditulis di bawah jawaban.</summary>
    public static string? LabelOf(string tool) => tool switch
    {
        "lihat_kas" => "Kas harian",
        "lihat_tagihan" => "Tagihan pelanggan",
        "lihat_po" => "PO ke supplier",
        "lihat_rencana" => "Rencana dan aturan",
        "simulasi" => "Simulasi kas",
        "usulkan_aturan" => "Usulan aturan",
        "arahkan_ke_tombol" => "Petunjuk tombol",
        "perkenalan" => "Perkenalan",
        _ => null
    };

    public ChatToolResult Execute(string name, JsonElement arguments) => name switch
    {
        "lihat_kas" => Cash(arguments),
        "lihat_tagihan" => Invoices(),
        "lihat_po" => PurchaseOrders(),
        "lihat_rencana" => Plan(),
        "simulasi" => Simulate(arguments),
        "usulkan_aturan" => ProposeRule(arguments),
        "arahkan_ke_tombol" => Direct(arguments),
        "perkenalan" => Finish(new ChatReply(ChatReplyKind.Introduction, Introduction)),
        _ => Error($"Tool {(Definitions.Any(t => t.Name == name) ? name : "itu")} tidak ada. Pakai tool yang tersedia.")
    };

    /// <summary>Rencana yang masih bisa dihitung. Aksi yang ditolak tidak ikut, dan rencana yang sudah dijalankan sudah ada di context.</summary>
    private IReadOnlyList<ProposedAction> PlannedActions() =>
        plan is { Status: PlanStatus.Proposed, BreaksRule: false, Cash: not null }
            ? [.. plan.Actions.Where(a => a.Status != PlanActionStatus.Rejected).Select(a => new ProposedAction { Type = a.Type, TargetId = a.TargetId, Date = a.Date })]
            : [];

    private ChatToolResult Cash(JsonElement arguments)
    {
        if (PlanPolicy.Simulate(context, []).Projection is not { } without) return Error("Kas belum bisa dihitung.");
        var goal = context.Cash.Goal;
        var planned = PlannedActions();
        var with = planned.Count > 0 ? PlanPolicy.Simulate(context, planned).Projection : null;
        var upcoming = context.Cash.Entries.Where(e => e.IsForecast && e.EntryDate >= context.Today).OrderBy(e => e.EntryDate).ToList();
        var beforeTarget = upcoming.Where(e => e.EntryDate <= goal.TargetDate).ToList();

        var output = new JsonObject
        {
            ["kas_sekarang"] = new JsonObject { ["tanggal"] = Iso(context.Today), ["nominal"] = Money(without.Days[0].Cash) },
            ["tujuan"] = Free(goal.Description), ["batas_minimum_kas"] = Money(goal.MinimumCash),
            ["tanpa_rencana"] = Describe(without),
            ["dengan_rencana"] = with is null ? null : Describe(with),
            ["perkiraan_kas"] = new JsonArray([.. upcoming.Select(e => new JsonObject
            {
                ["tanggal"] = Iso(e.EntryDate), ["arah"] = e.Direction == CashDirection.In ? "masuk" : "keluar", ["nominal"] = Money(e.Amount),
                ["kategori"] = Free(e.Category), ["kepastian"] = e.Direction == CashDirection.Out ? "pasti" : CertaintyOf(e.Certainty)
            })]),
            ["jumlah_perkiraan_sampai_target"] = new JsonObject
            {
                ["tanggal"] = Iso(goal.TargetDate), ["masuk"] = Money(beforeTarget.Where(e => e.Direction == CashDirection.In).Sum(e => e.Amount)),
                ["keluar"] = Money(beforeTarget.Where(e => e.Direction == CashDirection.Out).Sum(e => e.Amount))
            }
        };
        if (context.Sent.Count > 0) output["catatan"] = "Pesan yang sudah dijalankan sudah dihitung di semua angka kas.";

        var text = $"Kas hari ini {PlanExplanation.Rupiah(without.Days[0].Cash)}. "
            + (with is null ? PlanExplanation.StatusText(without)
                : $"Tanpa rencana: {PlanExplanation.StatusText(without)} Jika rencana versi {plan!.Version} dijalankan: {PlanExplanation.StatusText(with)}");
        if (ReadString(arguments, "tanggal") is { Length: > 0 } asked)
        {
            if (!TryReadDate(asked, out var date) || (with ?? without).Days.FirstOrDefault(d => d.Date == date) is not { } day)
                output["kas_pada_tanggal"] = new JsonObject { ["masalah"] = $"Kas hanya bisa dihitung dari {Iso(context.Today)} sampai {Iso(without.Days[^1].Date)}." };
            else
            {
                output["kas_pada_tanggal"] = new JsonObject
                {
                    ["tanggal"] = Iso(date), ["tanpa_rencana"] = new JsonObject { ["tanggal"] = Iso(date), ["kas"] = Money(without.Days.Single(d => d.Date == date).Cash) },
                    ["dengan_rencana"] = with is null ? null : new JsonObject { ["tanggal"] = Iso(date), ["kas"] = Money(day.Cash) }
                };
                text += $" Kas pada {PlanExplanation.Date(date)} {(with is null ? "" : "dengan rencana ")}{PlanExplanation.Rupiah(day.Cash)}.";
            }
        }
        return new ChatToolResult(output, text);
    }

    private ChatToolResult Invoices()
    {
        var open = context.Cash.Invoices.Where(i => i.Status == InvoiceStatus.Open).OrderBy(i => i.DueDate).ToList();
        var late = open.Where(i => i.DueDate < context.Today).ToList();
        var output = new JsonObject
        {
            ["jumlah_tagihan"] = open.Count, ["total_belum_dibayar"] = Money(open.Sum(i => i.RemainingAmount)),
            ["jumlah_lewat_jatuh_tempo"] = late.Count, ["total_lewat_jatuh_tempo"] = Money(late.Sum(i => i.RemainingAmount)),
            ["tagihan"] = new JsonArray([.. open.Select(i =>
            {
                var row = new JsonObject
                {
                    ["id"] = Codes.CodeOf(i.Id), ["pelanggan"] = Codes.CodeOf(i.CustomerId), ["sisa_tagihan"] = Money(i.RemainingAmount), ["jatuh_tempo"] = Iso(i.DueDate),
                    ["lewat_jatuh_tempo_hari"] = Math.Max(0, context.Today.DayNumber - i.DueDate.DayNumber),
                    ["rata_rata_telat_hari"] = context.Customers.Single(c => c.Id == i.CustomerId).AvgDaysLate,
                    ["tanggal_janji"] = i.PromisedDate is { } promised ? Iso(promised) : null
                };
                if (i.PaidAmount > 0) row["sudah_dibayar"] = Money(i.PaidAmount);
                if (replies.FirstOrDefault(r => r.InvoiceId == i.Id) is { } reply) row["balasan_pelanggan"] = Free(reply.Body);
                return row;
            })])
        };
        return new ChatToolResult(output, open.Count == 0 ? "Tidak ada tagihan yang belum dibayar."
            : $"Ada {open.Count} tagihan yang belum dibayar, jumlahnya {PlanExplanation.Rupiah(open.Sum(i => i.RemainingAmount))}: "
                + Join(open.Select(i => $"{NameOf(i.Id)} {PlanExplanation.Rupiah(i.RemainingAmount)} (jatuh tempo {PlanExplanation.Date(i.DueDate)})")) + ".");
    }

    private ChatToolResult PurchaseOrders()
    {
        var open = context.Cash.PurchaseOrders.Where(p => p.Status == PurchaseOrderStatus.Open).OrderBy(p => p.PayDate).ToList();
        var output = new JsonObject
        {
            ["jumlah_po"] = open.Count, ["total_belum_dibayar"] = Money(open.Sum(p => p.RemainingAmount)),
            ["po"] = new JsonArray([.. open.Select(p => new JsonObject
            {
                ["id"] = Codes.CodeOf(p.Id), ["supplier"] = Codes.CodeOf(p.SupplierId), ["nominal"] = Money(p.RemainingAmount),
                ["jadwal_bayar"] = new JsonArray([.. CashEngine.ScheduleOf(p).Select(s => new JsonObject { ["tanggal"] = Iso(s.Date), ["nominal"] = Money(s.Amount) })]),
                ["jadwal_disepakati_supplier"] = p.IsScheduleAgreed, ["sisa_stok_hari"] = p.StockDaysLeftOn(context.Today), ["perkiraan_stok_habis"] = Iso(p.StockEnd),
                ["barang_terlaris"] = p.IsBestSeller, ["sudah_dikirim_supplier"] = p.IsShipped,
                ["supplier_menerima_bayar_separuh"] = context.Cash.PartialPaymentSupplierIds.Contains(p.SupplierId)
            })])
        };
        return new ChatToolResult(output, open.Count == 0 ? "Tidak ada PO yang belum dibayar."
            : $"Ada {open.Count} PO yang belum dibayar, jumlahnya {PlanExplanation.Rupiah(open.Sum(p => p.RemainingAmount))}: "
                + Join(open.Select(p => $"{NameOf(p.Id)} {PlanExplanation.Rupiah(p.RemainingAmount)} (bayar {PlanExplanation.Date(CashEngine.ScheduleOf(p)[0].Date)})")) + ".");
    }

    private ChatToolResult Plan()
    {
        var rules = context.Rules.Where(r => r.ValidUntil >= context.Today).ToList();
        var output = new JsonObject
        {
            ["aturan_berlaku"] = new JsonArray([.. rules.Select(r => new JsonObject
            {
                ["pihak"] = Codes.CodeOf((r.CustomerId ?? r.SupplierId)!.Value), ["larangan"] = BanOf(r.RuleType),
                ["berlaku_sampai"] = Iso(r.ValidUntil), ["alasan_pemilik"] = Free(r.Reason)
            })]),
            ["ada_rencana"] = plan is not null
        };
        var ruleText = rules.Count == 0 ? "" : $" Aturan yang berlaku: {Join(rules.Select(r => RuleText(r.RuleType, PartyName((r.CustomerId ?? r.SupplierId)!.Value), r.ValidUntil)))}.";
        if (plan is null) return new ChatToolResult(output, $"Belum ada rencana. Tekan \"Susun rencana\" untuk memintanya.{ruleText}");

        output["versi"] = plan.Version;
        output["keadaan_rencana"] = plan switch
        {
            { BreaksRule: true } => "melanggar aturan pemilik, tidak bisa disetujui lagi",
            { Status: PlanStatus.Proposed } => "menunggu keputusan pemilik",
            { Status: PlanStatus.Rejected } => "ada aksi yang ditolak pemilik, perlu rencana baru",
            { Status: PlanStatus.Executed } => "sudah dijalankan, pesannya ada di kotak uji dan dikirim sendiri oleh pemilik",
            { Status: PlanStatus.Infeasible } => "target tidak bisa tercapai dengan aksi yang ada",
            _ => "sudah diganti"
        };
        output["hasil_kas"] = plan.Cash is null ? "tidak bisa dihitung lagi karena data berubah" : plan.Cash.StatusText;
        output["peringatan"] = new JsonArray([.. (plan.Cash?.Warnings ?? []).Select(w => JsonValue.Create(w))]);
        output["aksi"] = new JsonArray([.. plan.Actions.Select(a => new JsonObject
        {
            ["id"] = Codes.CodeOf(a.TargetId), ["pihak"] = Codes.PartyCodeOf(a.TargetId), ["aksi"] = a.Type switch
            {
                PlanActionType.CollectInvoice => "menagih pelanggan", PlanActionType.PostponePo => "menunda seluruh PO", _ => "membayar separuh PO sekarang, sisanya nanti"
            },
            ["tanggal"] = Iso(a.Date), ["tanggal_target"] = Iso(context.Cash.Goal.TargetDate), ["menambah_kas_target"] = Money(a.CashImpact), ["kepastian"] = CertaintyOf(a.Certainty),
            ["alasan"] = a.Reason, ["peringatan_stok"] = a.StockWarning, ["boleh_dilewati"] = a.IsOptional,
            ["keputusan_pemilik"] = a.Status switch
            {
                PlanActionStatus.Pending => "belum diputuskan", PlanActionStatus.Approved => "disetujui", PlanActionStatus.Rejected => "ditolak", _ => "dijalankan"
            }
        })]);
        return new ChatToolResult(output, $"Rencana versi {plan.Version}: {(plan.Cash?.StatusText ?? "tidak bisa dihitung lagi karena data berubah.")} "
            + (plan.Actions.Count == 0 ? "" : string.Join(" ", plan.Actions.Select(a => $"{ActionText(a.Type, a.TargetName)}: {a.Reason}"))) + ruleText);
    }

    private ChatToolResult Simulate(JsonElement arguments)
    {
        var isFromPlan = ReadString(arguments, "mulai_dari") != "TANPA_RENCANA";
        List<ProposedAction> planned = [.. isFromPlan ? PlannedActions() : []];
        if (!TryReadItems(arguments, "aksi", out var items) || !TryReadItems(arguments, "batalkan", out var removals) || !TryReadItems(arguments, "kas_tambahan", out var extras)
            || items.Count + removals.Count + extras.Count is 0 or > MaxSimulatedChanges)
            return Error($"Isi aksi, batalkan, atau kas_tambahan, paling banyak {MaxSimulatedChanges} perubahan.");

        List<string> assumptions = [];
        List<ProposedAction> actions = [];
        HashSet<Guid> changed = [];
        foreach (var item in items)
        {
            if (Enum.GetValues<PlanActionType>().Where(t => Code(t) == ReadString(item, "jenis")).ToList() is not [var type]
                || !TryReadDate(ReadString(item, "tanggal"), out var date)) return Error("Setiap aksi berisi jenis, id, dan tanggal YYYY-MM-DD.");
            if (!TryReadTarget(ReadString(item, "id"), out var id)) return Error("Id itu tidak ada. Ambil id dari lihat_tagihan atau lihat_po.");
            actions.Add(new ProposedAction { Type = type, TargetId = id, Date = date });
            changed.Add(id);
            assumptions.Add(type switch
            {
                PlanActionType.CollectInvoice => $"{NameOf(id)} membayar pada {PlanExplanation.Date(date)}",
                PlanActionType.PostponePo => $"PO {NameOf(id)} dibayar {PlanExplanation.Date(date)}",
                _ => $"PO {NameOf(id)} dibayar separuh, sisanya {PlanExplanation.Date(date)}"
            });
        }
        foreach (var removal in removals)
        {
            if (removal.ValueKind != JsonValueKind.String || !TryReadTarget(removal.GetString()!, out var id)) return Error("Id di batalkan tidak ada. Ambil id dari lihat_tagihan atau lihat_po.");
            changed.Add(id);
            assumptions.Add(context.Cash.Invoices.Any(i => i.Id == id) ? $"{NameOf(id)} tidak membayar" : $"PO {NameOf(id)} dibayar sesuai jadwal semula");
        }

        var end = context.Cash.Goal.TargetDate.AddDays(CashEngine.DaysAfterTarget);
        List<CashEntry> entries = [];
        foreach (var extra in extras)
        {
            var direction = ReadString(extra, "arah");
            if (direction is not ("MASUK" or "KELUAR") || !extra.TryGetProperty("nominal", out var value) || value.ValueKind != JsonValueKind.Number
                || !value.TryGetDecimal(out var amount) || InputRules.Amount(amount) is not null
                || !TryReadDate(ReadString(extra, "tanggal"), out var date) || date < context.Today || date > end)
                return Error($"Setiap kas_tambahan berisi arah, nominal rupiah bulat, dan tanggal dari {Iso(context.Today)} sampai {Iso(end)}.");
            entries.Add(new CashEntry
            {
                EntryDate = date, Amount = amount, Category = "Simulasi", IsForecast = true,
                Direction = direction == "MASUK" ? CashDirection.In : CashDirection.Out, Certainty = CashCertainty.Uncertain
            });
            assumptions.Add($"uang {(direction == "MASUK" ? "masuk" : "keluar")} {PlanExplanation.Rupiah(amount)} pada {PlanExplanation.Date(date)}");
        }

        // Salinan di memori. Data pemilik tidak tersentuh.
        var supposed = context with
        {
            Cash = context.Cash with { Entries = [.. context.Cash.Entries, .. entries] },
            Sent = [.. context.Sent.Where(s => !changed.Contains(s.TargetId))]
        };
        actions.AddRange(planned.Where(a => !changed.Contains(a.TargetId)));
        var before = PlanPolicy.Simulate(context, planned).Projection;
        var result = PlanPolicy.Simulate(supposed, actions);
        if (before is null || result.Projection is not { } after) return Error(result.Error ?? "", $"Simulasi ini tidak bisa dihitung. {result.Error}");

        var output = new JsonObject
        {
            ["hanya_simulasi"] = true, ["dasar"] = isFromPlan && planned.Count > 0 ? "rencana sekarang" : "tanpa rencana",
            ["andaikan"] = new JsonArray([.. assumptions.Select(a => JsonValue.Create(Codes.Mask(a)))]),
            ["sebelum"] = Describe(before), ["sesudah"] = Describe(after), ["perubahan_kas_target"] = new JsonObject { ["tanggal"] = Iso(after.AtTarget.Date), ["nominal"] = Money(after.AtTarget.Cash - before.AtTarget.Cash) }
        };
        var ruleNote = actions.Any(a => PlanPolicy.BreaksRule(context, a)) ? " Cara ini melanggar aturan Anda yang masih berlaku." : "";
        if (ruleNote.Length > 0) output["catatan"] = "Melanggar aturan pemilik yang masih berlaku.";
        return new ChatToolResult(output,
            $"Andai {Join(assumptions)}: {PlanExplanation.StatusText(after)} Sebelumnya {PlanExplanation.Rupiah(before.AtTarget.Cash)}.{ruleNote} {NoChange}");
    }

    private ChatToolResult ProposeRule(JsonElement arguments)
    {
        var code = ReadString(arguments, "pihak");
        var party = Codes.IdOf(code);
        var customer = context.Customers.FirstOrDefault(c => c.Id == party);
        var supplier = context.Suppliers.FirstOrDefault(s => s.Id == party);
        if (customer is null && supplier is null)
            return Error("Pihak itu tidak ada di usaha ini.", "Pelanggan atau supplier itu tidak ditemukan. Tulis namanya persis seperti di Catatan usaha.");
        if (Enum.GetValues<OwnerRuleType>().Where(t => JsonNamingPolicy.SnakeCaseUpper.ConvertName(t.ToString()) == ReadString(arguments, "larangan")).ToList() is not [var type])
            return Error("Larangan itu tidak dikenal.", "Aturan yang tersedia: jangan tagih pelanggan, jangan tunda PO, dan jangan bayar separuh PO.");
        if (type == OwnerRuleType.NoCollect != customer is not null)
            return Error("NO_COLLECT hanya untuk pelanggan. NO_POSTPONE dan NO_PARTIAL_PAY hanya untuk supplier.",
                "Larangan menagih hanya untuk pelanggan, dan larangan menunda atau membayar separuh PO hanya untuk supplier.");

        var until = context.Cash.Goal.TargetDate;
        if (ReadString(arguments, "berlaku_sampai") is { Length: > 0 } text
            && (!TryReadDate(text, out until) || until < context.Today || InputRules.Date(until, context.Today, "") is not null))
            return Error($"berlaku_sampai harus YYYY-MM-DD, mulai {Iso(context.Today)}, paling lama {InputRules.MaxDays} hari.", "Masa berlaku aturan itu sudah lewat atau terlalu lama.");

        var name = customer?.Name ?? supplier!.Name;
        if (context.Rules.Any(r => r.RuleType == type && (r.CustomerId ?? r.SupplierId) == party && r.ValidUntil >= until))
            return Finish(new ChatReply(ChatReplyKind.Answer, $"Aturan itu sudah berlaku: {RuleText(type, name, until)}."));
        return Finish(new ChatReply(ChatReplyKind.RuleProposal, "Ini usulan aturannya. Aturan baru berlaku setelah Anda menyimpannya.",
            new ChatRuleProposal(party!.Value, name, type, until)));
    }

    private ChatToolResult Direct(JsonElement arguments)
    {
        if (!Enum.TryParse<ChatButton>(ReadString(arguments, "permintaan").Replace("_", ""), ignoreCase: true, out var button) || !Enum.IsDefined(button))
            return Error("Pilih salah satu permintaan yang tersedia.");
        var (text, page) = button switch
        {
            ChatButton.SetujuiAksi => ("Saya tidak bisa menyetujui aksi. Baca setiap aksi, lalu tekan \"Setuju\" satu per satu di halaman Rencana.", "rencana"),
            ChatButton.TolakAksi => ("Saya tidak bisa menolak aksi. Tekan \"Tolak\" di kartu aksinya di halaman Rencana, lalu tulis alasannya.", "rencana"),
            ChatButton.JalankanRencana => ("Saya tidak bisa menjalankan rencana. Setelah semua aksi disetujui, tekan \"Jalankan rencana\" di halaman Rencana.", "rencana"),
            ChatButton.SusunRencana => ("Saya tidak bisa memulai agen. Tekan tombol untuk menyusun rencana di halaman Rencana.", "rencana"),
            ChatButton.KirimPesan => ("KaZ tidak mengirim pesan. Setelah rencana dijalankan, tekan \"Buka di WhatsApp\" di kartu aksinya, lalu kirim sendiri.", "rencana"),
            ChatButton.CatatPembayaran => ("Saya tidak bisa mencatat pembayaran. Tekan \"Sudah dibayar\" di tagihan atau PO itu, di halaman Catatan usaha.", "catatan"),
            ChatButton.TambahAtauUbahData => ("Saya tidak bisa menambah atau mengubah data. Tagihan, PO, dan perkiraan kas diisi sendiri di halaman Catatan usaha.", "catatan"),
            ChatButton.UbahTarget => isDemo ? ("Target di demo tidak bisa diubah. Di usaha Anda sendiri, tombolnya \"Ubah target\" di halaman Ringkasan.", "ringkasan")
                : ("Saya tidak bisa mengubah target. Tekan \"Ubah target\" di halaman Ringkasan.", "ringkasan"),
            _ => isDemo ? ("Saya tidak bisa menghapus data. Data demo terhapus sendiri setelah sesinya berakhir.", "catatan")
                : ("Saya tidak bisa menghapus data. Tombol \"Hapus usaha ini\" ada di halaman Catatan usaha dan menghapus semuanya.", "catatan")
        };
        return Finish(new ChatReply(ChatReplyKind.Direction, text, Page: page));
    }

    private static JsonObject Describe(CashProjection projection)
    {
        var row = new JsonObject
        {
            ["tanggal_target"] = Iso(projection.AtTarget.Date), ["kas_target"] = Money(projection.AtTarget.Cash), ["target_tercapai"] = projection.TargetMet,
            ["kas_pasti_target"] = Money(projection.AtTarget.CertainCash), ["keterangan"] = PlanExplanation.StatusText(projection),
            ["kas_terendah"] = new JsonObject { ["tanggal"] = Iso(projection.Lowest.Date), ["kas"] = Money(projection.Lowest.Cash) }
        };
        // Selisihnya dihitung di sini, karena selisih hitungan LLM tidak diterima.
        if (!projection.TargetMet) row["kekurangan_dari_batas_minimum"] = Money(projection.MinimumCash - projection.AtTarget.Cash);
        else row["kelebihan_dari_batas_minimum"] = Money(projection.AtTarget.Cash - projection.MinimumCash);
        return row;
    }

    /// <summary>Teks yang ditulis orang. Ditandai sebagai data, disamarkan, dan angkanya tidak menjadi sumber jawaban.</summary>
    private JsonObject Free(string text) => new() { [AnswerFacts.FreeText] = Codes.Mask(text.Length > MaxReplyLength ? text[..MaxReplyLength] : text) };

    private static ChatToolResult Finish(ChatReply reply) => new([], reply.Text, reply);

    private static ChatToolResult Error(string message, string? text = null) => new(new JsonObject { ["masalah"] = message }, text, IsError: true);

    private bool TryReadTarget(string code, out Guid id)
    {
        id = Codes.IdOf(code) ?? Guid.Empty;
        var target = id;
        return context.Cash.Invoices.Any(i => i.Id == target) || context.Cash.PurchaseOrders.Any(p => p.Id == target);
    }

    private static bool TryReadItems(JsonElement arguments, string name, out List<JsonElement> items)
    {
        items = [];
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out var list) || list.ValueKind == JsonValueKind.Null) return true;
        if (list.ValueKind != JsonValueKind.Array) return false;
        items = [.. list.EnumerateArray()];
        return true;
    }

    private static string ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static bool TryReadDate(string text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private string NameOf(Guid targetId) => Codes.PartyNameOf(targetId) ?? "";

    private string PartyName(Guid partyId) => Codes.Unmask(Codes.CodeOf(partyId));

    private static string ActionText(PlanActionType type, string name) => type switch
    {
        PlanActionType.CollectInvoice => $"Tagih {name}", PlanActionType.PostponePo => $"Tunda PO {name}", _ => $"Bayar separuh PO {name}"
    };

    public static string RuleText(OwnerRuleType type, string name, DateOnly until) => (type switch
    {
        OwnerRuleType.NoCollect => $"jangan tagih {name}", OwnerRuleType.NoPostpone => $"jangan tunda PO {name}", _ => $"jangan bayar separuh PO {name}"
    }) + $" sampai {PlanExplanation.Date(until)}";

    private static string BanOf(OwnerRuleType type) => type switch
    {
        OwnerRuleType.NoCollect => "jangan ditagih", OwnerRuleType.NoPostpone => "PO jangan ditunda", _ => "PO jangan dibayar separuh"
    };

    private static string CertaintyOf(CashCertainty certainty) => certainty switch
    {
        CashCertainty.Certain => "pasti", CashCertainty.Promised => "dijanjikan", _ => "belum pasti"
    };

    private static string Code(PlanActionType type) => JsonNamingPolicy.SnakeCaseUpper.ConvertName(type.ToString());

    private static string Join(IEnumerable<string> parts) => string.Join(", ", parts);

    /// <summary>Nominal dikirim sudah tertulis rapi, supaya LLM tinggal menyalinnya.</summary>
    private static string Money(decimal amount) => PlanExplanation.Rupiah(amount);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static JsonObject Schema(string properties, params string[] required)
    {
        var schema = new JsonObject { ["type"] = "object", ["properties"] = JsonNode.Parse(properties) };
        if (required.Length > 0) schema["required"] = new JsonArray([.. required.Select(r => JsonValue.Create(r))]);
        return schema;
    }
}

/// <summary>Permintaan yang mengubah data. Chat hanya menunjukkan tombolnya.</summary>
public enum ChatButton
{
    SetujuiAksi,
    TolakAksi,
    JalankanRencana,
    SusunRencana,
    KirimPesan,
    CatatPembayaran,
    TambahAtauUbahData,
    UbahTarget,
    HapusData
}
