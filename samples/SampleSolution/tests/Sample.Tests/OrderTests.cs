using Sample.Domain.Orders;
using Xunit;

namespace Sample.Tests;

public sealed class OrderTests
{
    [Fact]
    public void Total_SumsAllLines()
    {
        var order = new Order(Guid.NewGuid(), "Ada");
        order.AddLine("Keyboard", 2, 10m);
        order.AddLine("Mouse", 1, 5m);

        Assert.Equal(25m, order.Total);
    }

    [Fact]
    public void Place_WithoutLines_Throws()
    {
        var order = new Order(Guid.NewGuid(), "Ada");

        Assert.Throws<InvalidOperationException>(order.Place);
    }
}
