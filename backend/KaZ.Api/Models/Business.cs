namespace KaZ.Api.Models;

public class Business
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public bool IsDemo { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
}
