namespace Sample.Domain.Orders;

public sealed class OrderRepository
{
    private readonly Dictionary<Guid, Order> _orders = [];

    public Order Create(string customer)
    {
        var order = new Order(Guid.NewGuid(), customer);
        _orders[order.Id] = order;
        return order;
    }

    public Order? Find(Guid id) => _orders.GetValueOrDefault(id);

    public IReadOnlyCollection<Order> All() => _orders.Values;
}
