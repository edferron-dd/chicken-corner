using ChickenCorner.Data;
using ChickenCorner.Loyalty;
using ChickenCorner.Messaging;
using Ecomm.RabbitMQ.Messages;
using MassTransit;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddChickenCornerDb(builder.Configuration);

builder.Services.AddMassTransit(x =>
{
    x.SetEndpointNameFormatter(new DefaultEndpointNameFormatter("loyalty.", false));
    x.AddConsumer<AwardLoyaltyPointsConsumer>().Endpoint(e => e.Name = Queues.AwardLoyaltyPoints);
    x.AddConsumer<LoyaltyEnrolledConsumer>();
    x.AddConsumer<CustomerRegisteredConsumer>();
    x.AddConsumer<OrderStatusChangedConsumer>();

    x.UsingRabbitMq((ctx, cfg) =>
    {
        cfg.ConfigureHost(builder.Configuration);
        cfg.ConfigureEndpoints(ctx);
    });
});

var host = builder.Build();
await DbSetup.EnsureDbAsync(host.Services);
await host.RunAsync();
