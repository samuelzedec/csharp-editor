using Humanizer;

namespace Sample.Domain.Orders;

public sealed class Order(Guid id, string customer)
{
    private readonly List<OrderLine> _lines = [];

    public Guid Id { get; } = id;
    public string Customer { get; } = customer;
    public OrderStatus Status { get; private set; } = OrderStatus.Draft;
    public IReadOnlyList<OrderLine> Lines => _lines;

    public decimal Total => _lines.Sum(line => line.Total);

    public string Summary => $"{Customer}: {"item".ToQuantity(_lines.Count)}, total {Total:0.00}";

    public void AddLine(string product, int quantity, decimal unitPrice)
    {
        if (Status is not OrderStatus.Draft)
            throw new InvalidOperationException("Only draft orders can be changed.");

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        _lines.Add(new OrderLine(product, quantity, unitPrice));
    }

    public void Place()
    {
        if (_lines.Count == 0)
            throw new InvalidOperationException("An order needs at least one line.");

        Status = OrderStatus.Placed;
    }
}
