using Microsoft.AspNetCore.Mvc;

namespace Checkout;

[ApiController]
[Route("api/orders")]
public sealed class CheckoutController : ControllerBase
{
    [HttpPost("checkout")]
    public CheckoutResponse Checkout(CheckoutRequest request) =>
        new(DiscountService.Total(request.Subtotal, request.Discount));
}

public sealed record CheckoutRequest(decimal Subtotal, decimal Discount);
public sealed record CheckoutResponse(decimal Total);
