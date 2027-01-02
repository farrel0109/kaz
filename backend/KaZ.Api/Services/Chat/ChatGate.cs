using System.Collections.Concurrent;

namespace KaZ.Api.Services.Chat;

/// <summary>Satu pertanyaan pada satu waktu untuk setiap usaha. Di memori seperti AgentJobQueue, karena aplikasinya hanya satu proses.</summary>
public sealed class ChatGate
{
    private readonly ConcurrentDictionary<Guid, byte> _busy = new();

    public bool TryEnter(Guid businessId) => _busy.TryAdd(businessId, 0);

    public void Leave(Guid businessId) => _busy.TryRemove(businessId, out _);
}
