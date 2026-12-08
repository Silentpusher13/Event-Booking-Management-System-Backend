using EventBookingManagementSystem.Infrastructure.Security;

namespace EventBookingManagementSystem.Infrastructure
{
    /// <summary>Reads the bearer token, resolves the session and stores the CurrentUser in HttpContext.Items.</summary>
    public sealed class AuthMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<AuthMiddleware> _logger;

        public AuthMiddleware(RequestDelegate next, ILogger<AuthMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public async Task InvokeAsync(HttpContext context, SessionService sessions)
        {
            var header = context.Request.Headers.Authorization.ToString();
            if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var token = header["Bearer ".Length..].Trim();
                try
                {
                    var user = await sessions.ResolveAsync(token);
                    if (user is not null)
                    {
                        context.Items["CurrentUser"] = user;
                        context.Items["SessionToken"] = token;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not resolve the session token.");
                }
            }

            await _next(context);
        }
    }

    public class ApiException : Exception
    {
        public int StatusCode { get; }
        public string Code { get; }

        public ApiException(string message, int statusCode = StatusCodes.Status400BadRequest, string code = "BAD_REQUEST")
            : base(message)
        {
            StatusCode = statusCode;
            Code = code;
        }
    }

    public static class HttpContextExtensions
    {
        public static CurrentUser? CurrentUser(this HttpContext context) =>
            context.Items["CurrentUser"] as CurrentUser;

        public static CurrentUser RequireUser(this HttpContext context) =>
            context.CurrentUser() ?? throw new ApiException("Please sign in to continue.", 401, "UNAUTHENTICATED");
    }
}
