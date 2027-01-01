using System.Text.Json;
using KaZ.Api.Models;

namespace KaZ.Api.Services.Agent;

/// <summary>Menerjemahkan satu langkah agen menjadi kalimat untuk pemilik, tanpa nama tool dan tanpa kode nama.</summary>
public static class StepSummary
{
    public static string Of(string toolName, JsonElement input, JsonElement output, CodeNames? codes)
    {
        var isError = Text(output, "status") == "error";
        return toolName switch
        {
            "proyeksi_kas" => $"Menghitung kas harian {(Number(output, "pesan_terkirim_dihitung") > 0 ? "dengan pesan yang sudah dikirim" : "tanpa tindakan")}. Kas pada tanggal target {Money(output, "kas_target")}.",
            "cari_piutang" => $"Memeriksa piutang. {Count(output, "jumlah")} tagihan belum dibayar.",
            "cari_po" => $"Memeriksa PO ke supplier. {Count(output, "jumlah")} PO belum dibayar.",
            "baca_aturan_pemilik" => Rules(output),
            "simulasi_rencana" => $"Mencoba {Actions(input, codes)}. " + (isError
                ? "Cara ini tidak bisa dipakai, jadi agen mencari cara lain."
                : $"Kas pada tanggal target menjadi {Money(output, "kas_target")}, "
                    + (Flag(output, "memenuhi_target") ? "target tercapai." : "target belum tercapai.")),
            AgentTools.SubmitName when isError => "Rencana belum lolos pemeriksaan, jadi agen memperbaikinya.",
            AgentTools.SubmitName when Flag(input, "target_mustahil") => "Menyimpulkan bahwa target tidak bisa tercapai.",
            AgentTools.SubmitName => "Rencana lolos pemeriksaan dan diajukan kepada Anda.",
            PromiseProposer.ToolName => "Membaca balasan pelanggan.",
            AgentRunner.LlmErrorStep => "Layanan AI tidak memberi jawaban.",
            AgentService.DataChangedStep => DataChanged(output, codes),
            AgentService.StoppedStep => "Agen berhenti sebelum rencana selesai.",
            _ => "Agen menyiapkan langkah berikutnya."
        };
    }

    private static string DataChanged(JsonElement output, CodeNames? codes)
    {
        Enum.TryParse<DataChange>(Text(output, "penyebab"), out var changes);
        var others = changes & ~DataChange.MorningCheck;
        var morning = changes == others ? null
            : MorningCheck.Describe(output.TryGetProperty("kejadian", out var events) ? events : default, codes);
        return morning is not null && others == 0 ? morning
            : $"Agen memeriksa ulang karena ada {Causes(others)}.{(morning is null ? "" : $" {morning}")}";
    }

    private static string Causes(DataChange change)
    {
        string[] causes =
        [
            .. new (DataChange Change, string Text)[]
            {
                (DataChange.InvoiceAdded, "invoice baru"),
                (DataChange.PurchaseOrderAdded, "PO baru"),
                (DataChange.CashAdded, "perkiraan kas baru"),
                (DataChange.InvoicePaid, "invoice yang sudah dibayar"),
                (DataChange.PurchaseOrderPaid, "PO yang sudah dibayar"),
                (DataChange.ForecastHappened, "perkiraan kas yang sudah terjadi"),
                (DataChange.ForecastMoved, "perkiraan kas yang pindah tanggal"),
                (DataChange.ForecastRemoved, "perkiraan kas yang dihapus"),
                (DataChange.GoalChanged, "target baru"),
                (DataChange.SupplierAnswered, "jawaban supplier"),
                (DataChange.PartlyPaid, "pembayaran sebagian")
            }.Where(c => change.HasFlag(c.Change)).Select(c => c.Text)
        ];
        return causes.Length switch
        {
            0 => "data yang berubah",
            1 => causes[0],
            2 => $"{causes[0]} dan {causes[1]}",
            _ => $"{string.Join(", ", causes[..^1])}, dan {causes[^1]}"
        };
    }

    private static string Rules(JsonElement output)
    {
        var rejected = output.TryGetProperty("aksi_ditolak", out var list) && list.ValueKind == JsonValueKind.Array ? list.GetArrayLength() : 0;
        return $"Membaca aturan Anda. {Count(output, "jumlah")} larangan berlaku, {rejected} aksi pernah ditolak.";
    }

    private static string Actions(JsonElement input, CodeNames? codes)
    {
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("aksi", out var items) || items.ValueKind != JsonValueKind.Array)
            return "satu kombinasi";
        var texts = items.EnumerateArray().Select(item =>
        {
            var code = Text(item, "id");
            var target = codes?.Unmask(code) ?? code;
            return Text(item, "jenis") switch
            {
                "COLLECT_INVOICE" => $"menagih {target.Replace("invoice ", "")}",
                "POSTPONE_PO" => $"menunda {target}",
                "PARTIAL_PAY_PO" => $"membayar separuh {target}",
                _ => null
            };
        }).OfType<string>().ToList();
        return texts.Count == 0 ? "satu kombinasi" : string.Join(texts.Count == 2 ? " dan " : ", ", texts);
    }

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()! : "";

    private static bool Flag(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static decimal Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDecimal() : 0;

    private static string Money(JsonElement element, string name) => PlanExplanation.Rupiah(Number(element, name));

    private static string Count(JsonElement element, string name) => Number(element, name) is var count && count > 0 ? $"{count:0}" : "Tidak ada";
}
