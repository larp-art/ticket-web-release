using System.Security.Claims;

namespace LarpArt.Application.Interfaces;

public interface IOfflineTokenService
{
    string IssueOfflineToken(ClaimsPrincipal user);
}
