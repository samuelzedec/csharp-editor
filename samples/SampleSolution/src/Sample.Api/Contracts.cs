using Sample.Domain.Orders;

namespace Sample.Api;

public sealed record CreateOrderLine(string Product, int Quantity, decimal UnitPrice);

public sealed record CreateOrderRequest(string Customer, IReadOnlyList<CreateOrderLine> Lines);

public sealed record OrderResponse(Guid Id, string Customer, string Status, decimal Total, string Summary)
{
  public static OrderResponse From(Order order) =>
    new(order.Id, order.Customer, order.Status.ToString(), order.Total, order.Summary);
}
