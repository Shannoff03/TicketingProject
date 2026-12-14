using System.Security.Claims;
using ClientRequestTracker.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ClientRequestTracker.Infrastructure
{
    /// <summary>
    /// Redirects users who must change their initial/temporary password
    /// to the change password screen before they can access the application.
    /// </summary>
    public sealed class ForcePasswordChangeFilter : IAsyncActionFilter
    {
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var user = context.HttpContext.User;
            if (user.Identity?.IsAuthenticated == true)
            {
                var mustChange = user.FindFirstValue(AppClaims.MustChangePassword);
                if (string.Equals(mustChange, "true", StringComparison.OrdinalIgnoreCase))
                {
                    var controller = context.RouteData.Values["controller"]?.ToString();
                    var action = context.RouteData.Values["action"]?.ToString();

                    // Allow changing password and logging out
                    if (!string.Equals(controller, "Account", StringComparison.OrdinalIgnoreCase) ||
                        (!string.Equals(action, "ChangePassword", StringComparison.OrdinalIgnoreCase) &&
                         !string.Equals(action, "Logout", StringComparison.OrdinalIgnoreCase)))
                    {
                        context.Result = new RedirectToActionResult("ChangePassword", "Account", null);
                        return;
                    }
                }
            }

            await next();
        }
    }
}
