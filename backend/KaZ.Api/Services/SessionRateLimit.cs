using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace KaZ.Api.Services;

/// <summary>Membatasi pembuatan sesi demo dan usaha nyata per alamat IP, dengan hitungan terpisah. Hitungannya di memori, jadi mulai dari nol saat aplikasi hidup lagi.</summary>
public static class SessionRateLimit
{
    public const string Policy = "demo-session";
    public const string NewBusinessPolicy = "new-business";

    public static IServiceCollection AddSessionRateLimit(this IServiceCollection services) => services.AddRateLimiter(limiter =>
    {
        limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        limiter.AddPolicy(Policy, http =>
        {
            var options = http.RequestServices.GetRequiredService<IOptions<DemoOptions>>().Value;
            return PerAddress(http, options.SessionsPerIp, options.SessionsPerIpWindow);
        });
        limiter.AddPolicy(NewBusinessPolicy, http =>
        {
            var options = http.RequestServices.GetRequiredService<IOptions<BusinessOptions>>().Value;
            return PerAddress(http, options.CreationsPerIp, options.CreationsPerIpWindow);
        });
        limiter.OnRejected = async (context, cancellationToken) =>
        {
            var wait = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : TimeSpan.Zero;
            context.HttpContext.Response.Headers.RetryAfter = $"{Math.Ceiling(wait.TotalSeconds):0}";
            var subject = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == NewBusinessPolicy
                ? "usaha baru" : "sesi demo";
            await context.HttpContext.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Detail = $"Terlalu banyak {subject} dari jaringan ini. Coba lagi {Math.Max(1, Math.Ceiling(wait.TotalMinutes)):0} menit lagi."
            }, cancellationToken);
        };
    });

    private static RateLimitPartition<string> PerAddress(HttpContext http, int limit, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(KeyOf(http.Connection.RemoteIpAddress),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = window });

    /// <summary>Satu pelanggan IPv6 biasanya mendapat satu blok /64, jadi seluruh blok dihitung sebagai satu alamat.</summary>
    public static string KeyOf(IPAddress? address)
    {
        if (address is null) return "";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? Convert.ToHexString(address.GetAddressBytes().AsSpan(0, 8))
            : address.ToString();
    }
}
