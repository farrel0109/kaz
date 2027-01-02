using System.Text.Json.Serialization;
using KaZ.Api.Models;
using KaZ.Api.Services.Chat;

namespace KaZ.Api.Contracts;

public record ChatRequest(string? Text);

/// <param name="Remaining">Sisa pertanyaan untuk sesi demo ini, atau untuk hari ini di usaha nyata.</param>
public record ChatStatusResponse(int MaxLength, int Remaining);

/// <param name="Sources">Data yang dibaca untuk jawaban ini.</param>
/// <param name="Rule">Usulan aturan yang belum tersimpan.</param>
/// <param name="Page">Halaman tempat tombol yang dimaksud berada.</param>
public record ChatResponse(
    ChatReplyKind Kind, string Text, IReadOnlyList<string> Sources, ChatRuleProposal? Rule, string? Page, bool IsSimulation, int Remaining);

/// <summary>Aturan yang disimpan pemilik dari usulan chat. Tidak ada teks bebas, jadi isinya selalu pilihan yang dikenal kode.</summary>
public record SaveRuleRequest(
    [property: JsonRequired] Guid PartyId, [property: JsonRequired] OwnerRuleType RuleType, [property: JsonRequired] DateOnly ValidUntil);

/// <param name="RunId">Null jika agen tidak berjalan. Alasannya ada di Message.</param>
public record SaveRuleResponse(string Message, Guid? RunId);
