using System.Diagnostics.CodeAnalysis;
using Remotely.Server.Auth;

namespace Remotely.Server.Extensions;

public static class IHeaderDictionaryExtensions
{
    /// <summary>
    /// Gets the organization ID of the signed-in user, as set by <see cref="ExpiringTokenFilter"/>.
    /// </summary>
    /// <param name="headers"></param>
    /// <param name="organizationId"></param>
    /// <returns></returns>
    public static bool TryGetOrganizationId(
        this IHeaderDictionary headers, 
        [NotNullWhen(true)] out string? organizationId)
    {
        organizationId = null;

        if (!headers.TryGetValue("OrganizationId", out var orgId))
        {
            return false;
        }

        organizationId = $"{orgId}";
        
        if (string.IsNullOrWhiteSpace(organizationId))
        {
            return false;
        }

        return true;
    }
}
