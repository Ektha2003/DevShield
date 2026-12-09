namespace Fixture.Shop;

public interface IOrders
{
    OrderDto Find();
}

public class OrderDto
{
    public string Name { get; set; } = "";
}

public class Orders : IOrders
{
    public OrderDto Find() => new();
}

[Route("api/[controller]")]
public class OrdersController(IOrders orders)
{
    public IOrders Service { get; } = orders;

    [HttpGet("list")]
    public OrderDto List() => Service.Find();
}
