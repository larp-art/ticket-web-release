using LarpArt.Domain.Enums;

namespace LarpArt.Application.Interfaces;

public interface ITicketService
{
    Task<OrderResult> PlaceOrderAsync(PlaceOrderRequest request, CancellationToken ct = default);
    Task<bool> CheckIpRateLimitAsync(string ip, CancellationToken ct = default);
    Task<int> GetUserTicketCountForTypeAsync(Guid userId, Guid ticketTypeId, CancellationToken ct = default);
}

public record PlaceOrderRequest(
    Guid UserId,
    string IpAddress,
    bool UserHasUnlimitedPermission,
    IReadOnlyList<OrderLineRequest> Lines
);

public record OrderLineRequest(
    Guid TicketTypeId,
    int Quantity,
    TicketCategory Category
);

public record OrderResult(bool Success, Guid? OrderId, string? Error);
