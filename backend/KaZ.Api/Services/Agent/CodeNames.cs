using System.Text.RegularExpressions;

namespace KaZ.Api.Services.Agent;

/// <summary>Mengganti nama dan ID dengan kode sebelum dikirim ke LLM, lalu mengembalikannya untuk pemilik.</summary>
/// <remarks>Singkatan, salah ketik, dan nama panggilan yang tidak ada di database tetap bisa lolos.</remarks>
public sealed partial class CodeNames
{
    private const string SharedName = "NAMA_DISAMARKAN";

    // Kata umum di nama usaha. Tidak mengungkap identitas, dan sering muncul di kalimat biasa.
    private static readonly HashSet<string> GenericWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "toko", "warung", "kios", "grosir", "agen", "supplier", "pemasok", "distributor", "pelanggan",
        "cv", "pt", "ud", "tb", "pak", "bapak", "bu", "ibu", "dan", "baru"
    };

    private readonly Dictionary<Guid, string> _codes = [];
    private readonly Dictionary<Guid, string> _parties = [];
    private readonly Dictionary<string, Guid> _ids = [];
    private readonly Dictionary<string, string> _displayNames = [];
    private readonly Dictionary<string, string> _masks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Regex? _knownNames;

    public CodeNames(AgentContext context)
    {
        foreach (var customer in context.Customers.OrderBy(c => c.Id)) Add("PELANGGAN", customer.Id, customer.Name);
        foreach (var supplier in context.Suppliers.OrderBy(s => s.Id)) Add("SUPPLIER", supplier.Id, supplier.Name);

        var names = context.Customers.Select(c => (c.Name, Code: _codes[c.Id]))
            .Concat(context.Suppliers.Select(s => (s.Name, Code: _codes[s.Id]))).ToList();
        foreach (var (name, code) in names) AddMask(name, code);
        foreach (var (name, code) in names)
        {
            // Angka saja tidak disamarkan, supaya tanggal di alasan pemilik tidak rusak.
            var fragments = WordPattern().Matches(name).Select(m => m.Value)
                .Where(w => !GenericWords.Contains(w) && !w.All(char.IsDigit) && !names.Any(n => IsSame(n.Name, w)));
            foreach (var fragment in fragments) AddMask(fragment, code);
        }
        if (_masks.Count > 0)
        {
            // Yang terpanjang lebih dulu, supaya nama lengkap menang atas potongannya.
            var alternatives = _masks.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape);
            _knownNames = new Regex($@"(?<!\w)({string.Join('|', alternatives)})(?!\w)", RegexOptions.IgnoreCase);
        }

        foreach (var invoice in context.Cash.Invoices.OrderBy(i => i.Id)) AddOwned("INV", "invoice", invoice.Id, invoice.CustomerId);
        foreach (var po in context.Cash.PurchaseOrders.OrderBy(p => p.Id)) AddOwned("PO", "PO", po.Id, po.SupplierId);
    }

    public string CodeOf(Guid id) => _codes[id];

    /// <summary>Kode pelanggan atau supplier dari satu invoice atau PO.</summary>
    public string PartyCodeOf(Guid targetId) => _parties[targetId];

    /// <summary>Nama asli pelanggan atau supplier dari satu invoice atau PO, hanya untuk pemilik. Null jika datanya tidak ada lagi.</summary>
    public string? PartyNameOf(Guid targetId) => _parties.TryGetValue(targetId, out var code) ? _displayNames[code] : null;

    public Guid? IdOf(string code) => _ids.TryGetValue(code, out var id) ? id : null;

    /// <summary>Menyamarkan nama lengkap dan potongannya di teks bebas dari pemilik.</summary>
    public string Mask(string text) => _knownNames is null
        ? text
        : RepeatedCode().Replace(_knownNames.Replace(text, m => _masks[m.Value]), "$1");

    public string Unmask(string text) =>
        CodePattern().Replace(text, m => _displayNames.GetValueOrDefault(m.Value, m.Value));

    [GeneratedRegex(@"\b(PELANGGAN|SUPPLIER|INV|PO)_\d+\b")]
    public static partial Regex CodePattern();

    [GeneratedRegex(@"\b((?:PELANGGAN|SUPPLIER)_\d+|NAMA_DISAMARKAN)(?:\s+\1\b)+")]
    private static partial Regex RepeatedCode();

    [GeneratedRegex(@"\w+")]
    private static partial Regex WordPattern();

    /// <summary>Nama atau potongan yang dipakai beberapa pihak disamarkan tanpa menebak pemiliknya.</summary>
    private void AddMask(string text, string code) =>
        _masks[text] = _masks.TryGetValue(text, out var existing) && existing != code ? SharedName : code;

    private void AddOwned(string prefix, string label, Guid id, Guid partyId)
    {
        Add(prefix, id, $"{label} {_displayNames[_codes[partyId]]}");
        _parties[id] = _codes[partyId];
    }

    private void Add(string prefix, Guid id, string displayName)
    {
        var code = $"{prefix}_{_displayNames.Keys.Count(k => k.StartsWith(prefix + "_", StringComparison.Ordinal)) + 1}";
        _codes[id] = code;
        _ids[code] = id;
        _displayNames[code] = displayName;
    }

    private static bool IsSame(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
