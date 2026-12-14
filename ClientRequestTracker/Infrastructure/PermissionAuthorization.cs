using System.Security.Claims;
using ClientRequestTracker.Models;
using ClientRequestTracker.Repositories;
using Microsoft.AspNetCore.Authorization;

namespace ClientRequestTracker.Infrastructure
{
    /// <summary>Requires a feature permission. Admins always pass.</summary>
    public sealed class PermissionRequirement : IAuthorizationRequirement
    {
        public PermissionRequirement(string permission) => Permission = permission;
        public string Permission { get; }
    }

    public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
    {
        private readonly IPermissionRepository _permissions;

        public PermissionHandler(IPermissionRepository permissions) => _permissions = permissions;

        protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
        {
            var user = context.User;
            if (user.Identity?.IsAuthenticated != true) return;

            if (user.IsInRole(Roles.Admin))
            {
                context.Succeed(requirement);
                return;
            }

            if (int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                && await _permissions.HasAsync(userId, requirement.Permission))
            {
                context.Succeed(requirement);
            }
        }
    }
}
