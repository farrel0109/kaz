namespace KaZ.Api.Data;

public interface ICurrentBusiness
{
    Guid? BusinessId { get; }
}

/// <summary>Mengambil business_id dari token yang sudah diverifikasi, bukan dari URL, header, atau body.</summary>
public class TokenCurrentBusiness(IHttpContextAccessor accessor) : ICurrentBusiness
{
    public const string ClaimType = "business_id";

    public Guid? BusinessId
    {
        get
        {
            var user = accessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true) return null;
            return Guid.TryParse(user.FindFirst(ClaimType)?.Value, out var id) ? id : null;
        }
    }
}
