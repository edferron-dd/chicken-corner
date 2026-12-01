using System.Diagnostics;
using ChickenCorner.Data;
using ChickenCorner.Messaging;
using Ecomm.RabbitMQ.Messages;
using Ecomm.RabbitMQ.Messages.Customer;
using Ecomm.RabbitMQ.Messages.Logging;
using Ecomm.RabbitMQ.Messages.Ordering.Orders;
using Ecomm.RabbitMQ.Messages.Ordering.Orders.Update;
using MassTransit;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddChickenCornerDb(builder.Configuration);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

builder.Services.AddMassTransit(x =>
{
    // Request/response clients; replies come back on this instance's temporary response queue.
    x.AddRequestClient<ValidateCartCommand>(BusSetup.Queue(Queues.ValidateCart), RequestTimeout.After(s: 10));
    x.AddRequestClient<GetOrderStatusRequest>(BusSetup.Queue(Queues.GetOrderStatus), RequestTimeout.After(s: 10));
    x.UsingRabbitMq((ctx, cfg) =>
    {
        cfg.ConfigureHost(builder.Configuration);
        cfg.ConfigureEndpoints(ctx);
    });
});

var app = builder.Build();
await DbSetup.EnsureDbAsync(app.Services);

// Publishes a LoggingRequestResponseEvent (pub/sub) for every API call.
app.Use(async (ctx, next) =>
{
    if (!ctx.Request.Path.StartsWithSegments("/api")) { await next(); return; }
    var sw = Stopwatch.StartNew();
    await next();
    var bus = ctx.RequestServices.GetRequiredService<IPublishEndpoint>();
    try
    {
        await bus.Publish(new LoggingRequestResponseEvent
        {
            Service = "ChickenCorner.Web", Method = ctx.Request.Method, Path = ctx.Request.Path,
            StatusCode = ctx.Response.StatusCode, DurationMs = sw.ElapsedMilliseconds, At = DateTime.UtcNow
        });
    }
    catch { /* logging must never break a request */ }
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

var api = app.MapGroup("/api");

api.MapGet("/menu", () => new { items = Menu.Items, flavors = Menu.Flavors, pointsPerDollar = Menu.PointsPerDollar, taxRate = Menu.TaxRate });

// ---- Mock auth: the customer id is the "token" (X-Customer-Id header). ----
static object CustomerDto(Customer c) => new
{
    c.Id, c.Email, c.Name, c.Phone, c.IsLoyaltyMember, c.LoyaltyPoints, c.CreatedAt, c.LoyaltyJoinedAt
};

api.MapPost("/auth/register", async (RegisterRequest r, ChickenCornerDb db, IPublishEndpoint bus) =>
{
    if (string.IsNullOrWhiteSpace(r.Email) || string.IsNullOrWhiteSpace(r.Name))
        return Results.BadRequest(new { error = "Name and email are required" });
    var email = r.Email.Trim().ToLowerInvariant();
    if (await db.Customers.AnyAsync(c => c.Email == email))
        return Results.Conflict(new { error = "An account with that email already exists. Try signing in." });

    var c = new Customer { Email = email, Name = r.Name.Trim(), Phone = r.Phone, IsLoyaltyMember = r.JoinLoyalty, LoyaltyJoinedAt = r.JoinLoyalty ? DateTime.UtcNow : null };
    db.Customers.Add(c);
    await db.SaveChangesAsync();
    await bus.Publish(new CustomerRegisteredEvent { CustomerId = c.Id, Email = c.Email });
    if (r.JoinLoyalty) await bus.Publish(new LoyaltyEnrolledEvent { CustomerId = c.Id, Email = c.Email });
    return Results.Ok(CustomerDto(c));
});

api.MapPost("/auth/login", async (LoginRequest r, ChickenCornerDb db) =>
{
    var email = (r.Email ?? "").Trim().ToLowerInvariant();
    var c = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Email == email);
    return c is null ? Results.NotFound(new { error = "No account found for that email" }) : Results.Ok(CustomerDto(c));
});

async Task<Customer?> CurrentCustomer(HttpContext http, ChickenCornerDb db) =>
    Guid.TryParse(http.Request.Headers["X-Customer-Id"], out var id) ? await db.Customers.FindAsync(id) : null;

api.MapGet("/profile", async (HttpContext http, ChickenCornerDb db) =>
{
    var c = await CurrentCustomer(http, db);
    if (c is null) return Results.Unauthorized();
    var txns = await db.LoyaltyTransactions.AsNoTracking().Where(t => t.CustomerId == c.Id)
        .OrderByDescending(t => t.At).Take(20).Select(t => new { t.Points, t.Reason, t.At }).ToListAsync();
    var orders = await db.Orders.AsNoTracking().Where(o => o.CustomerId == c.Id)
        .OrderByDescending(o => o.CreatedAt).Take(10).Select(o => new { o.Id, o.Status, o.Total, o.PointsAwarded, o.CreatedAt }).ToListAsync();
    return Results.Ok(new { customer = CustomerDto(c), loyaltyHistory = txns, orders });
});

api.MapPost("/loyalty/join", async (HttpContext http, ChickenCornerDb db, IPublishEndpoint bus) =>
{
    var c = await CurrentCustomer(http, db);
    if (c is null) return Results.Unauthorized();
    if (!c.IsLoyaltyMember)
    {
        c.IsLoyaltyMember = true;
        c.LoyaltyJoinedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await bus.Publish(new LoyaltyEnrolledEvent { CustomerId = c.Id, Email = c.Email });
    }
    return Results.Ok(CustomerDto(c));
});

// ---- Orders ----
api.MapPost("/orders", async (HttpContext http, PlaceOrderRequest r, ChickenCornerDb db,
    IRequestClient<ValidateCartCommand> validate, IPublishEndpoint bus) =>
{
    var customer = await CurrentCustomer(http, db);

    var response = await validate.GetResponse<ValidateCartResult>(new ValidateCartCommand { Lines = r.Lines ?? new() });
    var cart = response.Message;
    if (!cart.IsValid) return Results.BadRequest(new { error = cart.Error });

    var guest = string.IsNullOrWhiteSpace(r.GuestName) ? customer?.Name : r.GuestName.Trim();
    if (string.IsNullOrWhiteSpace(guest)) return Results.BadRequest(new { error = "Please tell us a name for the order" });
    if (r.Fulfillment == "Delivery" && string.IsNullOrWhiteSpace(r.Address))
        return Results.BadRequest(new { error = "Delivery address is required" });

    var order = new Order
    {
        CustomerId = customer?.Id, GuestName = guest, Fulfillment = r.Fulfillment == "Delivery" ? "Delivery" : "Pickup",
        Address = r.Address, Subtotal = cart.Subtotal, Tax = cart.Tax, Total = cart.Total,
        Items = cart.Lines.Select(l => new OrderItem { MenuItemId = l.MenuItemId, Name = l.Name, Flavor = l.Flavor, Quantity = l.Quantity, UnitPrice = l.UnitPrice }).ToList()
    };
    order.History.Add(new OrderStatusHistory { OrderId = order.Id, Status = OrderStatuses.Created, At = order.CreatedAt });
    db.Orders.Add(order);
    await db.SaveChangesAsync();

    await bus.Publish(new OrderCreatedEvent { OrderId = order.Id, CustomerId = order.CustomerId, Total = order.Total, CreatedAt = order.CreatedAt });
    return Results.Ok(new { orderId = order.Id });
});

api.MapGet("/orders/{id:guid}", async (Guid id, ChickenCornerDb db) =>
{
    var o = await db.Orders.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id);
    return o is null ? Results.NotFound() : Results.Ok(new
    {
        o.Id, o.GuestName, o.Status, o.Fulfillment, o.Address, o.Subtotal, o.Tax, o.Total, o.PointsAwarded, o.CreatedAt, o.CustomerId,
        items = o.Items.Select(i => new { i.Name, i.Flavor, i.Quantity, i.UnitPrice })
    });
});

// Status comes from the order processor via request/response over RabbitMQ.
api.MapGet("/orders/{id:guid}/status", async (Guid id, IRequestClient<GetOrderStatusRequest> client) =>
{
    var res = await client.GetResponse<GetOrderStatusResult>(new GetOrderStatusRequest { OrderId = id });
    return res.Message.Found ? Results.Ok(res.Message) : Results.NotFound();
});

api.MapPost("/orders/{id:guid}/cancel", async (Guid id, ISendEndpointProvider send) =>
{
    var ep = await send.GetSendEndpoint(BusSetup.Queue(Queues.CancelOrder));
    await ep.Send(new CancelOrderCommand { OrderId = id, Reason = "Cancelled by customer" });
    return Results.Accepted();
});

app.Run();

record RegisterRequest(string Email, string Name, string? Phone, bool JoinLoyalty);
record LoginRequest(string? Email);
record PlaceOrderRequest(List<CartLine>? Lines, string? GuestName, string? Fulfillment, string? Address);
