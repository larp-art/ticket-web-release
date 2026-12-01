using LarpArt.Application.Interfaces;
using LarpArt.Domain.Entities;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace LarpArt.Infrastructure.Services;

public class TicketService(AppDbContext db) : ITicketService
{
    private const int MaxTicketsPerTypePerUser = 3;
    private const int MaxTicketsPerHourPerIp = 3;

    public async Task<bool> CheckIpRateLimitAsync(string ip, CancellationToken ct = default)
    {
        var since = DateTime.UtcNow.AddHours(-1);
        var count = await db.Orders
            .Where(o => o.CreatedFromIp == ip && o.CreatedAt >= since)
            .SelectMany(o => o.Tickets)
            .CountAsync(ct);

        return count < MaxTicketsPerHourPerIp;
    }

    public async Task<int> GetUserTicketCountForTypeAsync(Guid userId, Guid ticketTypeId, CancellationToken ct = default)
    {
        return await db.Orders
            .Where(o => o.UserId == userId && o.Status != OrderStatus.Cancelled)
            .SelectMany(o => o.Tickets)
            .Where(t => t.TicketTypeId == ticketTypeId)
            .CountAsync(ct);
    }

    public async Task<OrderResult> PlaceOrderAsync(PlaceOrderRequest request, CancellationToken ct = default)
    {
        if (!request.UserHasUnlimitedPermission)
        {
            if (!await CheckIpRateLimitAsync(request.IpAddress, ct))
                return new OrderResult(false, null, "Maximal 3 Tickets pro Stunde von dieser IP-Adresse.");
        }

        foreach (var line in request.Lines)
        {
            var ticketType = await db.TicketTypes.FindAsync([line.TicketTypeId], ct);
            if (ticketType == null || !ticketType.IsActive)
                return new OrderResult(false, null, $"Tickettyp {line.TicketTypeId} nicht verfügbar.");

            if (ticketType.RequiresApplication && line.Category != TicketCategory.Standard)
                return new OrderResult(false, null, $"Tickettyp '{ticketType.Name}' erfordert ein Bewerbungsverfahren.");

            if (!request.UserHasUnlimitedPermission)
            {
                var existing = await GetUserTicketCountForTypeAsync(request.UserId, line.TicketTypeId, ct);
                if (existing + line.Quantity > MaxTicketsPerTypePerUser)
                    return new OrderResult(false, null,
                        $"Maximal {MaxTicketsPerTypePerUser} Tickets vom Typ '{ticketType.Name}' pro Person.");
            }

            var soldCount = await db.Tickets
                .Where(t => t.TicketTypeId == line.TicketTypeId)
                .CountAsync(ct);

            if (soldCount + line.Quantity > ticketType.TotalCapacity)
                return new OrderResult(false, null, $"Nicht genügend Kapazität für '{ticketType.Name}'.");
        }

        var order = new Order
        {
            Id = Guid.NewGuid(),
            UserId = request.UserId,
            CreatedFromIp = request.IpAddress,
            Status = OrderStatus.Confirmed,
            ConfirmedAt = DateTime.UtcNow,
            Tickets = request.Lines.SelectMany(line =>
                Enumerable.Range(0, line.Quantity).Select(_ => new Ticket
                {
                    Id = Guid.NewGuid(),
                    TicketTypeId = line.TicketTypeId,
                    Category = line.Category,
                    TicketCode = GenerateTicketCode()
                })
            ).ToList()
        };

        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);

        return new OrderResult(true, order.Id, null);
    }

    private static string GenerateTicketCode()
        => $"TKT-{Guid.NewGuid().ToString("N")[..8].ToUpper()}";
}
