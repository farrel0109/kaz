namespace KaZ.Api.Data;

/// <summary>Usaha untuk pekerjaan latar belakang, yang tidak punya token. Diisi dari agent_runs, bukan dari pengguna.</summary>
public sealed class JobBusiness : ICurrentBusiness
{
    public Guid? BusinessId { get; private set; }

    public void Use(Guid businessId)
    {
        if (BusinessId is not null) throw new InvalidOperationException("Satu scope hanya untuk satu usaha.");
        BusinessId = businessId;
    }
}
