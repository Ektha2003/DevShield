var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.MapGet("/api/orders/{id:int}", (int id) => Results.Ok(new OrderResponse(id, "standard", 25m)));
app.MapPost("/api/orders/checkout", (CheckoutRequest input) => Results.Ok(new { input.Code, Total = 25m }));
app.Run();

public sealed record CheckoutRequest(string Code);
public sealed record OrderResponse(int Id, string Code, decimal Total);
