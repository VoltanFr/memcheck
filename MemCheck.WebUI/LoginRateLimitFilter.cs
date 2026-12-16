using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using System;
using System.Threading.RateLimiting;
using System.Threading.Tasks;

namespace MemCheck.WebUI;

public sealed class LoginRateLimitFilter : IAsyncResourceFilter, IDisposable
{
    private readonly PartitionedRateLimiter<string> limiter = PartitionedRateLimiter.Create<string, string>(ip =>
        RateLimitPartition.GetSlidingWindowLimiter(ip, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(5),
            SegmentsPerWindow = 30,
            QueueLimit = 0
        }));

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        if (HttpMethods.IsPost(http.Request.Method))
        {
            using var lease = limiter.AttemptAcquire(http.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown");
            if (!lease.IsAcquired)
            {
                context.Result = new StatusCodeResult(StatusCodes.Status429TooManyRequests);
                return;
            }
        }
        await next();
    }

    public void Dispose() => limiter.Dispose();
}
