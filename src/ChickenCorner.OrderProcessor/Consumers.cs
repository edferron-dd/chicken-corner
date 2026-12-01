using ChickenCorner.Data;
using ChickenCorner.Messaging;
using Ecomm.RabbitMQ.Messages;
using Ecomm.RabbitMQ.Messages.Customer;
using Ecomm.RabbitMQ.Messages.Logging;
using Ecomm.RabbitMQ.Messages.Ordering.Orders;
using Ecomm.RabbitMQ.Messages.Ordering.Orders.Update;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace ChickenCorner.OrderProcessor;

/// Request/response: prices and validates a cart.
public class ValidateCartConsumer : IConsumer<ValidateCartCommand>
{
    public async Task Consume(ConsumeContext<ValidateCartCommand> context)
    {
        var lines = new List<PricedLine>();
        foreach (var l in context.Message.Lines)
        {
            var item = Menu.Find(l.MenuItemId);
            if (item is null || l.Quantity < 1 || l.Quantity > 50)
            {
                await context.RespondAsync(new ValidateCartResult { IsValid = false, Error = $"Invalid item '{l.MenuItemId}' or quantity" });
                return;
            }
            if (item.HasFlavor && (string.IsNullOrEmpty(l.Flavor) || !Menu.Flavors.Contains(l.Flavor)))
            {
                await context.RespondAsync(new ValidateCartResult { IsValid = false, Error = $"Pick a flavor for {item.Name}" });
                return;
            }
            lines.Add(new PricedLine(item.Id, item.Name, l.Quantity, item.HasFlavor ? l.Flavor : null, item.Price));
        }
        if (lines.Count == 0)
        {
            await context.RespondAsync(new ValidateCartResult { IsValid = false, Error = "Your cart is empty" });
            return;
        }
        var subtotal = lines.Sum(l => l.UnitPrice * l.Quantity);
        var tax = Math.Round(subtotal * Menu.TaxRate, 2);
        await context.RespondAsync(new ValidateCartResult
        {
            IsValid = true, Subtotal = subtotal, Tax = tax, Total = subtotal + tax, Lines = lines
        });
    }
}

/// Request/response: current order status.
public class GetOrderStatusConsumer(ChickenCornerDb db) : IConsumer<GetOrderStatusRequest>
{
    public async Task Consume(ConsumeContext<GetOrderStatusRequest> context)
    {
        var o = await db.Orders.AsNoTracking().Include(x => x.History)
            .FirstOrDefaultAsync(x => x.Id == context.Message.OrderId);
        if (o is null)
        {
            await context.RespondAsync(new GetOrderStatusResult { Found = false, OrderId = context.Message.OrderId });
            return;
        }
        await context.RespondAsync(new GetOrderStatusResult
        {
            Found = true, OrderId = o.Id, Status = o.Status, PointsAwarded = o.PointsAwarded, UpdatedAt = o.UpdatedAt,
            History = o.History.OrderBy(h => h.At).Select(h => new StatusHistoryEntry(h.Status, h.At)).ToList()
        });
    }
}

/// Pub/sub: a new order kicks off the scheduled status progression.
public class OrderCreatedConsumer(ChickenCornerDb db, IConfiguration cfg, ILogger<OrderCreatedConsumer> log)
    : IConsumer<OrderCreatedEvent>
{
    public async Task Consume(ConsumeContext<OrderCreatedEvent> context)
    {
        var delay = TimeSpan.FromSeconds(cfg.GetValue("Order:SecondsToPreparing", 20));
        var scheduled = await context.ScheduleSend(BusSetup.Queue(Queues.AdvanceOrder), delay,
            new AdvanceOrderCommand { OrderId = context.Message.OrderId, ToStatus = OrderStatuses.Preparing });
        var order = await db.Orders.FindAsync(context.Message.OrderId);
        if (order is not null)
        {
            order.ScheduleTokenId = scheduled.TokenId;
            await db.SaveChangesAsync();
        }
        log.LogInformation("Order {OrderId} scheduled to move to Preparing in {Delay}s", context.Message.OrderId, delay.TotalSeconds);
    }
}

/// Scheduled command: moves an order along Created -> Preparing -> Completed -> Delivered.
public class AdvanceOrderConsumer(ChickenCornerDb db, IConfiguration cfg, ILogger<AdvanceOrderConsumer> log)
    : IConsumer<AdvanceOrderCommand>
{
    private static readonly string[] Flow = { OrderStatuses.Created, OrderStatuses.Preparing, OrderStatuses.Completed, OrderStatuses.Delivered };

    public async Task Consume(ConsumeContext<AdvanceOrderCommand> context)
    {
        var order = await db.Orders.FindAsync(context.Message.OrderId);
        if (order is null || order.Status == OrderStatuses.Cancelled) return;

        var to = context.Message.ToStatus;
        if (Array.IndexOf(Flow, to) <= Array.IndexOf(Flow, order.Status)) return; // already there (redelivery)

        var previous = order.Status;
        order.Status = to;
        order.UpdatedAt = DateTime.UtcNow;
        db.OrderStatusHistory.Add(new OrderStatusHistory { OrderId = order.Id, Status = to, At = order.UpdatedAt });

        var next = to switch
        {
            OrderStatuses.Preparing => (Status: OrderStatuses.Completed, Seconds: cfg.GetValue("Order:SecondsToCompleted", 30)),
            OrderStatuses.Completed => (Status: OrderStatuses.Delivered, Seconds: cfg.GetValue("Order:SecondsToDelivered", 25)),
            _ => (Status: "", Seconds: 0)
        };
        if (next.Status != "")
        {
            var scheduled = await context.ScheduleSend(BusSetup.Queue(Queues.AdvanceOrder), TimeSpan.FromSeconds(next.Seconds),
                new AdvanceOrderCommand { OrderId = order.Id, ToStatus = next.Status });
            order.ScheduleTokenId = scheduled.TokenId;
        }
        else order.ScheduleTokenId = null;
        await db.SaveChangesAsync();

        await context.Publish(new OrderStatusChangedEvent
        {
            OrderId = order.Id, CustomerId = order.CustomerId, PreviousStatus = previous, Status = to, At = order.UpdatedAt
        });

        if (to == OrderStatuses.Completed)
        {
            await context.Publish(new OrderBumpedEvent { OrderId = order.Id, At = order.UpdatedAt });

            // Signed-in loyalty members earn points when their order completes (point-to-point command).
            if (order.CustomerId is { } customerId)
            {
                var member = await db.Customers.AsNoTracking().AnyAsync(c => c.Id == customerId && c.IsLoyaltyMember);
                if (member)
                {
                    var points = (int)Math.Floor(order.Subtotal) * Menu.PointsPerDollar;
                    var endpoint = await context.GetSendEndpoint(BusSetup.Queue(Queues.AwardLoyaltyPoints));
                    await endpoint.Send(new AwardLoyaltyPointsCommand
                    {
                        CustomerId = customerId, OrderId = order.Id, Points = points, Reason = $"Order {order.Id.ToString()[..8]}"
                    });
                }
            }
        }
        log.LogInformation("Order {OrderId}: {From} -> {To}", order.Id, previous, to);
    }
}

/// Point-to-point command: cancel an order and its pending scheduled progression.
public class CancelOrderConsumer(ChickenCornerDb db, IMessageScheduler scheduler, ILogger<CancelOrderConsumer> log) : IConsumer<CancelOrderCommand>
{
    public async Task Consume(ConsumeContext<CancelOrderCommand> context)
    {
        var order = await db.Orders.FindAsync(context.Message.OrderId);
        if (order is null) return;
        if (order.Status is not (OrderStatuses.Created or OrderStatuses.Preparing))
        {
            log.LogInformation("Order {OrderId} can't be cancelled from {Status}", order.Id, order.Status);
            return;
        }
        if (order.ScheduleTokenId is { } token)
            await scheduler.CancelScheduledSend(BusSetup.Queue(Queues.AdvanceOrder), token);

        var previous = order.Status;
        order.Status = OrderStatuses.Cancelled;
        order.ScheduleTokenId = null;
        order.UpdatedAt = DateTime.UtcNow;
        db.OrderStatusHistory.Add(new OrderStatusHistory { OrderId = order.Id, Status = OrderStatuses.Cancelled, At = order.UpdatedAt });
        await db.SaveChangesAsync();

        await context.Publish(new OrderStatusChangedEvent
        {
            OrderId = order.Id, CustomerId = order.CustomerId, PreviousStatus = previous,
            Status = OrderStatuses.Cancelled, At = order.UpdatedAt
        });
    }
}

public class LoggingConsumer(ILogger<LoggingConsumer> log) : IConsumer<LoggingRequestResponseEvent>
{
    public Task Consume(ConsumeContext<LoggingRequestResponseEvent> context)
    {
        var m = context.Message;
        log.LogInformation("[{Service}] {Method} {Path} -> {Status} in {Ms}ms", m.Service, m.Method, m.Path, m.StatusCode, m.DurationMs);
        return Task.CompletedTask;
    }
}
