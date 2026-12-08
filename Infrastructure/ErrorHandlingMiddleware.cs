using Microsoft.Data.SqlClient;

namespace EventBookingManagementSystem.Infrastructure
{
    /// <summary>Turns domain exceptions into consistent JSON problem responses.</summary>
    public class ErrorHandlingMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<ErrorHandlingMiddleware> _logger;

        public ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await _next(context);
            }
            catch (ApiException ex)
            {
                await WriteAsync(context, ex.StatusCode, ex.Code, ex.Message);
            }
            catch (SqlException ex) when (ex.Number is 1205 or 2601 or 2627)
            {
                _logger.LogWarning(ex, "Database concurrency/constraint error on {Path}.", context.Request.Path);
                await WriteAsync(context, StatusCodes.Status409Conflict, "CONFLICT",
                    ex.Number == 1205
                        ? "Another request changed this data at the same time. Please try again."
                        : "That record already exists.");
            }
            catch (Exception ex) when (ex is BadHttpRequestException or InvalidOperationException &&
                                        ex.Message.Contains("multipart", StringComparison.OrdinalIgnoreCase))
            {
                await WriteAsync(context, StatusCodes.Status400BadRequest, "INVALID_UPLOAD", "The uploaded file could not be read.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error on {Method} {Path}.", context.Request.Method, context.Request.Path);
                await WriteAsync(context, StatusCodes.Status500InternalServerError, "INTERNAL_ERROR",
                    "Something went wrong on the server. Please try again.");
            }
        }

        private static async Task WriteAsync(HttpContext context, int status, string code, string message)
        {
            if (context.Response.HasStarted) return;
            context.Response.Clear();
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new { code, error = message });
        }
    }
}
