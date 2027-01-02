namespace KaZ.Api.Models;

public enum AgentRunTrigger
{
    Manual,
    ActionRejected,
    RuleProposal,
    PromiseProposal,
    CustomerReplied,

    /// <summary>Dimulai sendiri setelah pemilik mengubah data dan kode menghitung bahwa rencana baru diperlukan.</summary>
    DataChanged,

    /// <summary>Pemilik menyimpan aturan dari Tanya KaZ dan targetnya jadi tidak tercapai.</summary>
    RuleSaved
}

public enum AgentRunStatus
{
    Running,
    Completed,
    Infeasible,
    LimitReached,
    Failed
}

public class AgentRun : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid GoalId { get; set; }
    public AgentRunTrigger Trigger { get; set; }
    public AgentRunStatus Status { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

/// <summary>Satu langkah agen. Input dan output disimpan persis seperti yang dilihat LLM, yaitu dengan nama yang sudah disamarkan.</summary>
public class AgentStep : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public Guid RunId { get; set; }
    public int StepNo { get; set; }
    public required string ToolName { get; set; }
    public required string Input { get; set; }
    public required string Output { get; set; }
    public int DurationMs { get; set; }
    public int TokenCount { get; set; }

    /// <summary>Model yang memilih langkah ini, atau yang terakhir dicoba jika gagal. Kosong jika tidak ada panggilan LLM yang selesai.</summary>
    public string? Model { get; set; }
}
