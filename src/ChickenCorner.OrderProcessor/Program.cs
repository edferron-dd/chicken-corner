using ChickenCorner.Data;
using ChickenCorner.Messaging;
using ChickenCorner.OrderProcessor;
using Ecomm.RabbitMQ.Messages;
using MassTransit;
using Quartz;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddChickenCornerDb(builder.Configuration);

// In-memory Quartz scheduler backing MassTransit message scheduling (ScheduleSend / CancelScheduledSend).
// Run a single replica of this service.
builder.Services.AddQuartz(q => q.SchedulerName = "MassTransit-Scheduler");
builder.Services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);

builder.Services.AddMassTransit(x =>
{
    x.SetEndpointNameFormatter(new DefaultEndpointNameFormatter("order-processor.", false));
    x.AddQuartzConsumers(o => { });
    x.AddMessageScheduler(BusSetup.Queue(Queues.Scheduler));

    x.AddConsumer<ValidateCartConsumer>().Endpoint(e => e.Name = Queues.ValidateCart);
    x.AddConsumer<GetOrderStatusConsumer>().Endpoint(e => e.Name = Queues.GetOrderStatus);
    x.AddConsumer<CancelOrderConsumer>().Endpoint(e => e.Name = Queues.CancelOrder);
    x.AddConsumer<AdvanceOrderConsumer>().Endpoint(e => e.Name = Queues.AdvanceOrder);
    x.AddConsumer<OrderCreatedConsumer>();
    x.AddConsumer<LoggingConsumer>();

    x.UsingRabbitMq((ctx, cfg) =>
    {
        cfg.ConfigureHost(builder.Configuration);
        cfg.UseMessageScheduler(BusSetup.Queue(Queues.Scheduler));
        cfg.ConfigureEndpoints(ctx);
    });
});

var host = builder.Build();
await DbSetup.EnsureDbAsync(host.Services);
await host.RunAsync();
