using System.Security.Cryptography;
using System.Text;

namespace KaZ.Api.Services;

/// <summary>Kode masuk usaha nyata: 20 karakter acak (100 bit), jadi tidak bisa ditebak dan cukup disimpan sebagai SHA-256.</summary>
public static class AccessCode
{
    public const int Length = 20;

    // Tanpa I, L, O, dan U, supaya tidak tertukar saat disalin dengan tangan.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>Contoh bentuknya: XXXXX-XXXXX-XXXXX-XXXXX.</summary>
    public static string Create() => string.Join('-', RandomNumberGenerator.GetString(Alphabet, Length).Chunk(5).Select(c => new string(c)));

    /// <summary>Huruf kecil, spasi, dan tanda hubung tidak berpengaruh. Null jika bentuknya bukan kode akses.</summary>
    public static string? Hash(string? code)
    {
        var clean = new string([.. (code ?? "").Where(c => c != '-' && !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant).Select(c => c switch
        {
            'O' => '0',
            'I' or 'L' => '1',
            _ => c
        })]);
        return clean.Length == Length && clean.All(Alphabet.Contains)
            ? Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(clean))) : null;
    }
}
