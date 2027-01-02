namespace KaZ.Api.Models;

/// <summary>Satu pertanyaan ke Tanya KaZ, hanya untuk menghitung jatah. Isi chat tidak disimpan.</summary>
public class ChatMessage : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public DateTimeOffset SentAt { get; set; }
}
