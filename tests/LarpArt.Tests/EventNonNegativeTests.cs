using System.Text.Json;
using LarpArt.Api.Controllers;
using Xunit;

namespace LarpArt.Tests;

// Keine negativen Werte in Preis- und Mengenfeldern einer Veranstaltung (Rabatte sind eigene Rabattoptionen)
public class EventNonNegativeTests
{
    private static UpdateEventDetailRequest Request(string extra = "", string categories = "[]", string bookings = "[]", string discounts = "[]") =>
        JsonSerializer.Deserialize<UpdateEventDetailRequest>(
            $$"""{"title":"Con","slug":"con","minAge":0,"participantCategories":{{categories}},"additionalBookings":{{bookings}},"discountOptions":{{discounts}}{{extra}}}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    [Fact]
    public void Positive_values_pass() =>
        Assert.Null(EventsController.FirstNegativeValue(Request(
            categories: """[{"name":"SC","price":100,"count":20,"depositAmount":10}]""",
            bookings: """[{"name":"Essen","price":0,"totalCapacity":5}]""",
            discounts: """[{"label":"Verein","amount":10,"perCategory":false,"categoryAmounts":[5,null],"requiresReason":false,"requiresLogin":false}]""")));

    [Theory]
    [InlineData("""[{"name":"Essen","price":-10}]""", "Zusatzbuchung „Essen“: Preis")]
    [InlineData("""[{"name":"Bett","price":5,"totalCapacity":-1}]""", "Zusatzbuchung „Bett“: Plätze")]
    public void Negative_addon_values_are_rejected(string bookings, string expected) =>
        Assert.Equal(expected, EventsController.FirstNegativeValue(Request(bookings: bookings)));

    [Fact]
    public void Negative_category_and_event_values_are_rejected()
    {
        Assert.Equal("Ticketart „SC“: Preis", EventsController.FirstNegativeValue(Request(categories: """[{"name":"SC","price":-1}]""")));
        Assert.Equal("Ticketart „SC“: Kaution", EventsController.FirstNegativeValue(Request(categories: """[{"name":"SC","depositAmount":-5}]""")));
        Assert.Equal("Kaution", EventsController.FirstNegativeValue(Request(""","uniformDepositAmount":-3""")));
        Assert.Equal("Rabatt „Verein“", EventsController.FirstNegativeValue(Request(
            discounts: """[{"label":"Verein","amount":null,"perCategory":true,"categoryAmounts":[-5],"requiresReason":false,"requiresLogin":false}]""")));
    }
}
