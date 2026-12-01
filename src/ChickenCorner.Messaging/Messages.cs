// Contracts. One fanout exchange per message type is created by MassTransit,
// named "<Namespace>:<TypeName>" (e.g. Ecomm.RabbitMQ.Messages.Ordering.Orders.Update:OrderCreatedEvent).
// Events are published with an empty routing key. Commands go to named queues (see Queues).

namespace Ecomm.RabbitMQ.Messages
{
    public static class Queues
    {
        public const string ValidateCart = "orders.validateCart.v1";      // request/response
        public const string GetOrderStatus = "orders.getOrderStatus.v1";  // request/response
        public const string CancelOrder = "orders.cancelOrder.v1";        // command
        public const string AdvanceOrder = "orders.advanceOrder.v1";      // scheduled command
        public const string AwardLoyaltyPoints = "customer.awardLoyaltyPoints.v1"; // command
        public const string Scheduler = "quartz";
    }

    public static class OrderStatuses
    {
        public const string Created = "Created";
        public const string Preparing = "Preparing";
        public const string Completed = "Completed";
        public const string Delivered = "Delivered";
        public const string Cancelled = "Cancelled";
    }
}

namespace Ecomm.RabbitMQ.Messages.Ordering.Orders
{
    public record CartLine(string MenuItemId, int Quantity, string? Flavor);

    // Request/response (MassTransit request client -> temporary response queue)
    public record ValidateCartCommand { public List<CartLine> Lines { get; init; } = new(); }
    public record ValidateCartResult
    {
        public bool IsValid { get; init; }
        public string? Error { get; init; }
        public decimal Subtotal { get; init; }
        public decimal Tax { get; init; }
        public decimal Total { get; init; }
        public List<PricedLine> Lines { get; init; } = new();
    }
    public record PricedLine(string MenuItemId, string Name, int Quantity, string? Flavor, decimal UnitPrice);

    public record GetOrderStatusRequest { public Guid OrderId { get; init; } }
    public record GetOrderStatusResult
    {
        public bool Found { get; init; }
        public Guid OrderId { get; init; }
        public string Status { get; init; } = "";
        public int PointsAwarded { get; init; }
        public DateTime UpdatedAt { get; init; }
        public List<StatusHistoryEntry> History { get; init; } = new();
    }
    public record StatusHistoryEntry(string Status, DateTime At);

    // Point-to-point commands
    public record CancelOrderCommand { public Guid OrderId { get; init; } public string? Reason { get; init; } }
    public record AdvanceOrderCommand { public Guid OrderId { get; init; } public string ToStatus { get; init; } = ""; }
}

namespace Ecomm.RabbitMQ.Messages.Ordering.Orders.Update
{
    public record OrderCreatedEvent
    {
        public Guid OrderId { get; init; }
        public Guid? CustomerId { get; init; }
        public decimal Total { get; init; }
        public DateTime CreatedAt { get; init; }
    }
    public record OrderStatusChangedEvent
    {
        public Guid OrderId { get; init; }
        public Guid? CustomerId { get; init; }
        public string PreviousStatus { get; init; } = "";
        public string Status { get; init; } = "";
        public DateTime At { get; init; }
    }
    // Published when an order is bumped off the kitchen screen (Completed).
    public record OrderBumpedEvent { public Guid OrderId { get; init; } public DateTime At { get; init; } }
}

namespace Ecomm.RabbitMQ.Messages.Customer
{
    public record CustomerRegisteredEvent { public Guid CustomerId { get; init; } public string Email { get; init; } = ""; }
    public record LoyaltyEnrolledEvent { public Guid CustomerId { get; init; } public string Email { get; init; } = ""; }
    public record AwardLoyaltyPointsCommand
    {
        public Guid CustomerId { get; init; }
        public Guid? OrderId { get; init; }
        public int Points { get; init; }
        public string Reason { get; init; } = "";
    }
    public record LoyaltyPointsAwardedEvent
    {
        public Guid CustomerId { get; init; }
        public Guid? OrderId { get; init; }
        public int Points { get; init; }
        public int NewBalance { get; init; }
    }
}

namespace Ecomm.RabbitMQ.Messages.Logging
{
    public record LoggingRequestResponseEvent
    {
        public string Service { get; init; } = "";
        public string Method { get; init; } = "";
        public string Path { get; init; } = "";
        public int StatusCode { get; init; }
        public long DurationMs { get; init; }
        public DateTime At { get; init; }
    }
}
