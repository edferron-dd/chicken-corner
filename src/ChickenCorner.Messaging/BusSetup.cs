using System.Security.Authentication;
using Ecomm.RabbitMQ.Messages;
using MassTransit;
using Microsoft.Extensions.Configuration;

namespace ChickenCorner.Messaging;

public static class BusSetup
{
    /// <summary>Configures the RabbitMQ host (Amazon MQ uses amqps on 5671).</summary>
    public static void ConfigureHost(this IRabbitMqBusFactoryConfigurator cfg, IConfiguration config)
    {
        var host = config["RabbitMq:Host"] ?? "localhost";
        var useSsl = bool.Parse(config["RabbitMq:UseSsl"] ?? "false");
        var port = ushort.Parse(config["RabbitMq:Port"] ?? (useSsl ? "5671" : "5672"));
        var user = config["RabbitMq:Username"] ?? "guest";
        var pass = config["RabbitMq:Password"] ?? "guest";

        cfg.Host(host, port, "/", h =>
        {
            h.Username(user);
            h.Password(pass);
            if (useSsl)
            {
                h.UseSsl(s => s.Protocol = SslProtocols.Tls12 | SslProtocols.Tls13);
            }
        });
    }

    public static Uri Queue(string name) => new($"queue:{name}");
}
