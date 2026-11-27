using LarpArt.Application.Interfaces;
using LarpArt.Domain.Enums;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace LarpArt.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class TicketsController(AppDbContext db, ITicketService ticketService, IExportService exportService) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> PlaceOrder([FromBody] PlaceOrderApiRequest request, CancellationToken ct)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await db.Users.FindAsync([userId], ct);
        if (user == null) return Unauthorized();

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var hasUnlimited = user.UnlimitedTickets || User.IsInRole("Admin");

        var result = await ticketService.PlaceOrderAsync(new PlaceOrderRequest(
            userId, ip, hasUnlimited,
            request.Lines.Select(l => new OrderLineRequest(l.TicketTypeId, l.Quantity, l.Category)).ToList()
        ), ct);

        if (!result.Success)
            return BadRequest(new { error = result.Error });

        return Ok(new { orderId = result.OrderId });
    }

    [HttpGet("mine")]
    public async Task<IActionResult> GetMyOrders(CancellationToken ct)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var orders = await db.Orders
            .Include(o => o.Tickets).ThenInclude(t => t.TicketType).ThenInclude(tt => tt.Event)
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(ct);

        return Ok(orders.Select(o => new
        {
            o.Id,
            o.Status,
            o.CreatedAt,
            Tickets = o.Tickets.Select(t => new
            {
                t.Id,
                t.Category,
                TicketType = new
                {
                    t.TicketType.Id,
                    t.TicketType.Name,
                    t.TicketType.Price,
                    Event = new
                    {
                        t.TicketType.Event.Id,
                        t.TicketType.Event.Title,
                        t.TicketType.Event.Slug
                    }
                }
            })
        }));
    }

    [Authorize(Roles = "Admin,Editor,Kassenwart,Ticketverwaltung")]
    [HttpGet("event/{eventId}")]
    public async Task<IActionResult> GetEventOrders(Guid eventId, CancellationToken ct)
    {
        var orders = await db.Orders
            .Include(o => o.Tickets).ThenInclude(t => t.TicketType)
            .Where(o => o.Tickets.Any(t => t.TicketType.EventId == eventId))
            .OrderBy(o => o.CreatedAt)
            .ToListAsync(ct);

        // Benutzerdaten separat laden und zusammenführen
        var userIds = orders.Select(o => o.UserId).Distinct().ToList();
        var users = await db.Users
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email })
            .ToDictionaryAsync(u => u.Id, ct);

        var result = orders.Select(o => new
        {
            o.Id, o.Status, o.CreatedAt, o.CreatedFromIp,
            User = users.GetValueOrDefault(o.UserId),
            o.Tickets
        });

        return Ok(result);
    }

    [Authorize(Roles = "Admin,Kassenwart,Ticketverwaltung")]
    [HttpGet("event/{eventId}/export")]
    public async Task<IActionResult> ExportOrders(Guid eventId, CancellationToken ct)
    {
        var bytes = await exportService.ExportOrdersToExcelAsync(eventId, ct);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"bestellungen-{eventId:N}.xlsx");
    }
}

public record PlaceOrderApiRequest(IReadOnlyList<OrderLineApiRequest> Lines);
public record OrderLineApiRequest(Guid TicketTypeId, int Quantity, TicketCategory Category);
