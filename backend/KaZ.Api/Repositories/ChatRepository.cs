using KaZ.Api.Data;
using KaZ.Api.Models;
using KaZ.Api.Services.Chat;
using Microsoft.EntityFrameworkCore;

namespace KaZ.Api.Repositories;

public enum ChatReservation
{
    Reserved,
    TooFast,
    BusinessLimit,
    DailyLimit
}

public sealed record CustomerReplyText(Guid InvoiceId, string Body);

/// <summary>Jatah Tanya KaZ dan data yang hanya dibaca chat. Satu-satunya tabel yang ditulis adalah hitungan jatahnya sendiri.</summary>
public class ChatRepository(AppDbContext db)
{
    /// <param name="since">Awal hitungan jatah usaha. Null menghitung sejak awal, untuk sesi demo.</param>
    public Task<int> CountAsync(DateTimeOffset? since, CancellationToken cancellationToken) =>
        db.ChatMessages.CountAsync(m => since == null || m.SentAt >= since, cancellationToken);

    /// <summary>Memakai satu jatah usaha dan satu jatah harian aplikasi. Jika salah satu habis, keduanya tidak terpakai.</summary>
    public async Task<ChatReservation> ReserveAsync(
        Guid businessId, DateTimeOffset now, DateTimeOffset? since, ChatOptions limits, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Dua permintaan bersamaan dari usaha yang sama dihitung bergantian. Kunci ini tidak menahan agen menyimpan langkahnya.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM businesses WHERE id = {businessId} FOR NO KEY UPDATE", cancellationToken);
        if (await db.ChatMessages.MaxAsync(m => (DateTimeOffset?)m.SentAt, cancellationToken) > now - limits.MinInterval) return ChatReservation.TooFast;
        if (await CountAsync(since, cancellationToken) >= limits.MessagesPerBusiness) return ChatReservation.BusinessLimit;
        var day = DateOnly.FromDateTime(now.UtcDateTime);
        var used = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO agent_usage (day, run_count, business_run_count, chat_count) SELECT {day}, 0, 0, 1 WHERE {limits.MessagesPerDay} > 0
            ON CONFLICT (day) DO UPDATE SET chat_count = agent_usage.chat_count + 1
            WHERE agent_usage.chat_count < {limits.MessagesPerDay}
            """, cancellationToken);
        if (used == 0) return ChatReservation.DailyLimit;

        db.ChatMessages.Add(new ChatMessage { Id = Guid.NewGuid(), BusinessId = businessId, SentAt = now });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ChatReservation.Reserved;
    }

    /// <summary>Satu balasan untuk setiap tagihan yang belum lunas: yang terakhir dikonfirmasi pemilik, atau yang belum dikonfirmasi.</summary>
    public async Task<List<CustomerReplyText>> GetRepliesAsync(CancellationToken cancellationToken)
    {
        var replies = await db.InboundMessages.AsNoTracking()
            .Where(m => db.Invoices.Any(i => i.Id == m.InvoiceId && i.Status == InvoiceStatus.Open))
            .OrderByDescending(m => m.ConfirmedAt != null).ThenByDescending(m => m.ConfirmedAt).ThenBy(m => m.Id)
            .Select(m => new CustomerReplyText(m.InvoiceId, m.Body)).ToListAsync(cancellationToken);
        return [.. replies.DistinctBy(r => r.InvoiceId)];
    }
}
