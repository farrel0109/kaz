namespace KaZ.Api.Models;

public class Customer : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public required string Name { get; set; }
    public string? Email { get; set; }
    public int AvgDaysLate { get; set; }
}
