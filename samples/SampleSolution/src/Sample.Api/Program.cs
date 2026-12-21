using Sample.Api;
using Sample.Domain.Orders;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<OrderRepository>();

var app = builder.Build();

app.MapGet("/orders", (OrderRepository repository) =>
  repository.All().Select(OrderResponse.From));

app.MapPost("/orders", (CreateOrderRequest request, OrderRepository repository) =>
{
  var order = repository.Create(request.Customer);
  foreach (var line in request.Lines)
    order.AddLine(line.Product, line.Quantity, line.UnitPrice);

  return Results.Created($"/orders/{order.Id}", OrderResponse.From(order));
});

app.Run();
