namespace KaZ.Api.Models;

/// <summary>
/// Jumlah jalan agen dan pertanyaan chat per hari untuk seluruh aplikasi. Terpisah dari agent_runs, karena baris agent_runs ikut terhapus
/// bersama sesi demonya.
/// </summary>
public class AgentUsage
{
    public DateOnly Day { get; set; }
    public int RunCount { get; set; }

    /// <summary>Bagian dari RunCount yang dipakai usaha nyata, supaya sisanya tetap tersedia untuk demo.</summary>
    public int BusinessRunCount { get; set; }

    /// <summary>Pertanyaan ke Tanya KaZ. Jatahnya terpisah dari RunCount.</summary>
    public int ChatCount { get; set; }
}
