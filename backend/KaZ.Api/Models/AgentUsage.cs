namespace KaZ.Api.Models;

/// <summary>
/// Jumlah jalan agen per hari untuk seluruh aplikasi. Terpisah dari agent_runs, karena baris agent_runs ikut terhapus
/// bersama sesi demonya.
/// </summary>
public class AgentUsage
{
    public DateOnly Day { get; set; }
    public int RunCount { get; set; }
}
