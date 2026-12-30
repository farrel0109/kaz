namespace KaZ.Api.Models;

/// <summary>Data milik satu usaha. AppDbContext otomatis memasang filter business_id dan foreign key-nya.</summary>
public interface IBusinessOwned
{
    Guid BusinessId { get; set; }
}
