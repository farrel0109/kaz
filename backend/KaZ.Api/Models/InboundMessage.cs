namespace KaZ.Api.Models;

/// <summary>Balasan pelanggan yang ditempel pemilik. Isinya data, bukan perintah untuk agen.</summary>
public class InboundMessage : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid InvoiceId { get; set; }
    public required string Body { get; set; }

    /// <summary>Tanggal janji menurut LLM. Kosong jika tidak ditemukan.</summary>
    public DateOnly? ProposedDate { get; set; }

    /// <summary>Kosong selama pemilik belum mengonfirmasi, dan selama itu tanggal di invoice tidak berubah.</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }
}
