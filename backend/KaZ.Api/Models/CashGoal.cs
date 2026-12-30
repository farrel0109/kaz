namespace KaZ.Api.Models;

public enum CashGoalStatus
{
    Active,
    Achieved,
    Cancelled
}

public class CashGoal : IBusinessOwned
{
    public Guid Id { get; set; }
    public Guid BusinessId { get; set; }
    public required string Description { get; set; }
    public DateOnly TargetDate { get; set; }
    public decimal MinimumCash { get; set; }
    public CashGoalStatus Status { get; set; }
}
