using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EventBookingManagementSystem.Infrastructure.Security
{
    /// <summary>
    /// Marks an endpoint as requiring a signed-in user, optionally restricted to specific roles.
    /// Endpoints without this attribute are public.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
    public sealed class RequireAuthAttribute : Attribute
    {
        public string[] Roles { get; }
        public RequireAuthAttribute(params string[] roles) => Roles = roles;
    }

    public sealed class RoleAuthorizationFilter : IAsyncAuthorizationFilter
    {
        public Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var requirement = context.ActionDescriptor.EndpointMetadata
                .OfType<RequireAuthAttribute>()
                .LastOrDefault();

            if (requirement is null) return Task.CompletedTask;

            var user = context.HttpContext.Items["CurrentUser"] as CurrentUser;
            if (user is null)
            {
                context.Result = new UnauthorizedObjectResult(new
                {
                    code = "UNAUTHENTICATED",
                    error = "Please sign in to continue."
                });
                return Task.CompletedTask;
            }

            if (requirement.Roles.Length > 0 && !user.IsInRole(requirement.Roles))
            {
                context.Result = new ObjectResult(new
                {
                    code = "FORBIDDEN",
                    error = $"This action requires one of the following roles: {string.Join(", ", requirement.Roles)}."
                })
                { StatusCode = StatusCodes.Status403Forbidden };
            }

            return Task.CompletedTask;
        }
    }
}
