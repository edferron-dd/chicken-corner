
I need to build a demo ecommerce site called chickencorner. Use actual images and color scheme from datadoghq.com. The demo ecommerce site should mimic basic functionality from wingstop.com. Use a combination of the datadog log chicken wings as the logo.

The site should contain the following abilities simiar to wingstop.com
Place and order
Order status with states like created, preparing, completed, delivered or cancelled
Create an account
Join the loyalty program
If a customer is signed in and places and order assign points to their loyalty account
Provide a profile page that shows the user information and current loyalty points

This is a mock site so authentication does not have to be real. We do need to persists data
The eCommerce site should use .NET on AWS ECS
Messaging layer should use RabbitMQ running on AmazonMQ and the messaging library is MassTransit - https://masstransit.massient.com/
**

- Pub/sub events: one fanout exchange per message type (e.g. Ecomm.RabbitMQ.Messages.Ordering.Orders.Update:OrderBumpedEvent, ...Logging:LoggingRequestResponseEvent), bound to each consumer's queue exchange.
    
- These go out with an empty routing key, so there's no topic-pattern routing.
    
- Point-to-point commands: sent directly to named endpoint queues (e.g. orders.validateCart.v1, customer.getSessionMUserOffers, QuoteTime.MakePredictionCommand.v1).

- Request/response: MassTransit's per-instance temporary response queues (ip{n}_EcommApi_bus_...?temporary=true). The bus destination on our producer spans comes from these.

- Scheduling: MassTransit message scheduling (ScheduleMessage / CancelScheduledMessage).


**
Use RabbitMQ queues and topics to exchange messages between components using publish and subscribe

Pick a database to persist the data in AWS

