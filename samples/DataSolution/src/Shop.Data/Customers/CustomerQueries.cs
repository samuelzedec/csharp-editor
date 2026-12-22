using System.Data;

using Dapper;

namespace Shop.Data.Customers;

public sealed record Customer(int Id, string Name, DateOnly? Created, bool Active);

public sealed record CustomerTotal(int CustomerId, decimal Total);

/// <summary>Consultas Dapper com o SQL nos formatos de string que a IDE lê.</summary>
public sealed class CustomerQueries(IDbConnection connection)
{
    public Task<Customer?> FindAsync(int id) =>
        connection.QuerySingleOrDefaultAsync<Customer>("select id, name, created, active from customer where id = @id", new { id });

    public Task<IEnumerable<Customer>> SearchAsync(string name, bool active) =>
        connection.QueryAsync<Customer>(
            """
            select id, name, created, active
              from customer
             where name like @name
               and active = @active
             order by name
            """,
            new { name = $"%{name}%", active });

    public Task<IEnumerable<CustomerTotal>> TotalsAsync(decimal minimum) =>
        connection.QueryAsync<CustomerTotal>(@"
            select o.customer_id as CustomerId, sum(o.total) as Total
              from orders o
              join customer c on c.id = o.customer_id
             group by o.customer_id
            having sum(o.total) >= @minimum", new { minimum });

    public Task<int> DeactivateAsync(int id) =>
        connection.ExecuteAsync("update customer set active = false where id = @id", new { id });

    public Task<IEnumerable<Customer>> ActiveAsync() =>
        connection.QueryAsync<Customer>("select id, name from active_customer");
}
