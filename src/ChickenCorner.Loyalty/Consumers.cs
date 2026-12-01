using ChickenCorner.Data;
using Ecomm.RabbitMQ.Messages.Customer;
using Ecomm.RabbitMQ.Messages.Ordering.Orders.Update;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace ChickenCorner.Loyalty;

/// Point-to-point command from the order processor when a member's order completes.
public class AwardLoyaltyPointsConsumer(ChickenCornerDb db, ILogger<AwardLoyaltyPointsConsumer> log)
    : IConsumer<AwardLoyaltyPointsCommand>
{
    public async Task Consume(ConsumeContext<AwardLoyaltyPointsCommand> context)
    {
        var m = context.Message;
        // Idempotent per order (redeliveries must not double-award).
        if (m.OrderId is { } oid && await db.LoyaltyTransactions.AnyAsync(t => t.OrderId == oid && t.CustomerId == m.CustomerId))
            return;

        var customer = await db.Customers.FindAsync(m.CustomerId);
        if (customer is null || !customer.IsLoyaltyMember) return;

        customer.LoyaltyPoints += m.Points;
        db.LoyaltyTransactions.Add(new LoyaltyTransaction
        {
            CustomerId = customer.Id, OrderId = m.OrderId, Points = m.Points, Reason = m.Reason
        });
        if (m.OrderId is { } orderId)
        {
            var order = await db.Orders.FindAsync(orderId);
            if (order is not null) order.PointsAwarded = m.Points;
        }
        await db.SaveChangesAsync();

        await context.Publish(new LoyaltyPointsAwardedEvent
        {
            CustomerId = customer.Id, OrderId = m.OrderId, Points = m.Points, NewBalance = customer.LoyaltyPoints
        });
        log.LogInformation("Awarded {Points} pts to {Email}; balance {Balance}", m.Points, customer.Email, customer.LoyaltyPoints);
    }
}

/// Pub/sub: welcome bonus when a customer joins the loyalty program.
public class LoyaltyEnrolledConsumer(ChickenCornerDb db, ILogger<LoyaltyEnrolledConsumer> log)
    : IConsumer<LoyaltyEnrolledEvent>
{
    public async Task Consume(ConsumeContext<LoyaltyEnrolledEvent> context)
    {
        var id = context.Message.CustomerId;
        if (await db.LoyaltyTransactions.AnyAsync(t => t.CustomerId == id && t.OrderId == null && t.Reason == "Welcome bonus"))
            return;
        var customer = await db.Customers.FindAsync(id);
        if (customer is null) return;

        customer.LoyaltyPoints += Menu.WelcomeBonusPoints;
        db.LoyaltyTransactions.Add(new LoyaltyTransaction
        {
            CustomerId = id, Points = Menu.WelcomeBonusPoints, Reason = "Welcome bonus"
        });
        await db.SaveChangesAsync();
        await context.Publish(new LoyaltyPointsAwardedEvent
        {
            CustomerId = id, Points = Menu.WelcomeBonusPoints, NewBalance = customer.LoyaltyPoints
        });
        log.LogInformation("Welcome bonus for {Email}", customer.Email);
    }
}

public class CustomerRegisteredConsumer(ILogger<CustomerRegisteredConsumer> log) : IConsumer<CustomerRegisteredEvent>
{
    public Task Consume(ConsumeContext<CustomerRegisteredEvent> context)
    {
        log.LogInformation("New customer registered: {Email}", context.Message.Email);
        return Task.CompletedTask;
    }
}

public class OrderStatusChangedConsumer(ILogger<OrderStatusChangedConsumer> log) : IConsumer<OrderStatusChangedEvent>
{
    public Task Consume(ConsumeContext<OrderStatusChangedEvent> context)
    {
        log.LogInformation("Order {OrderId} {From}->{To} (customer {Customer})", context.Message.OrderId,
            context.Message.PreviousStatus, context.Message.Status, context.Message.CustomerId);
        return Task.CompletedTask;
    }
}
