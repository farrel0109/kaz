namespace KaZ.Api.Models;

public enum OutboundMessageStatus
{
    /// <summary>Tersimpan di kotak uji aplikasi. Tidak ada email yang dikirim keluar.</summary>
    TestInbox
}

/// <summary>Satu aksi hanya bisa punya satu pesan, dijaga indeks unik di database.</summary>
public class OutboundMessage : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid ActionId { get; set; }
    public required string Recipient { get; set; }
    public required string Body { get; set; }
    public OutboundMessageStatus Status { get; set; }
    public DateTimeOffset SentAt { get; set; }
}
