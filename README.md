# Chicken Corner

Demo wing-ordering site (Wingstop-style) built with .NET 10, MassTransit, RabbitMQ (Amazon MQ) and PostgreSQL (RDS), running on ECS Fargate. Datadog palette and imagery.

## Features
Place an order · order status (Created → Preparing → Completed → Delivered, or Cancelled) · create account · join Rewards · points awarded to signed-in members when an order completes · profile page with points and history. Auth is mocked (sign in by email; the customer id is the token).

## Services
| Service | Role |
|---|---|
| `ChickenCorner.Web` | ASP.NET minimal API + static UI behind an ALB |
| `ChickenCorner.OrderProcessor` | validates carts, serves status requests, schedules/cancels status progression (Quartz-backed MassTransit scheduler, **run 1 replica**) |
| `ChickenCorner.Loyalty` | awards points, welcome bonus |

## Messaging (MassTransit 8 / RabbitMQ)
- **Pub/sub events** – one fanout exchange per type, e.g. `Ecomm.RabbitMQ.Messages.Ordering.Orders.Update:OrderCreatedEvent`, `…:OrderStatusChangedEvent`, `…:OrderBumpedEvent`, `Ecomm.RabbitMQ.Messages.Customer:LoyaltyEnrolledEvent`, `Ecomm.RabbitMQ.Messages.Logging:LoggingRequestResponseEvent`. Empty routing key, each consumer has its own queue bound to the exchange.
- **Point-to-point commands** – `orders.cancelOrder.v1`, `orders.advanceOrder.v1`, `customer.awardLoyaltyPoints.v1`.
- **Request/response** – `orders.validateCart.v1`, `orders.getOrderStatus.v1`; replies arrive on the web instance's temporary bus queue.
- **Scheduling** – `ScheduleSend` / `CancelScheduledSend` (Quartz in-memory scheduler; Amazon MQ has no delayed-message plugin).

Contracts: `src/ChickenCorner.Messaging/Messages.cs`.

## AWS
All resources are tagged `ts_creator`, `ts_purpose`, `ts_team` via provider `default_tags` (`infra/terraform/main.tf`), plus `propagate_tags` on ECS services. Stack: VPC, ALB, ECS Fargate (ARM64), ECR, RDS PostgreSQL 16, Amazon MQ RabbitMQ 3.13, Secrets Manager, CloudWatch Logs.

```bash
aws sso login --profile ec2-demo
./scripts/deploy.sh          # provision + build + push + deploy
```
Tear down: `terraform -chdir=infra/terraform destroy`.

## Run locally
Postgres on :5432 (`postgres/postgres`, db `chickencorner`) and RabbitMQ on :5672, then `dotnet run` in each of the three `src/ChickenCorner.*` service folders. Shorten the order timers with `Order__SecondsToPreparing=4` etc.

## Observability (Datadog APM)
Automatic instrumentation via the Datadog .NET tracer (`Datadog.Trace.Bundle`) wired in the `Dockerfile` with the CLR profiler env vars. No code changes. Each ECS task runs a `datadog-agent` sidecar that receives traces on `localhost:8126`.

Unified service tags on every service (set in `infra/terraform/ecs.tf`, overridable via variables):
`service:chicken-stop-demo`, `env:demo`, `version:1.0`, `team:web`.

The agent sidecar is only added when an API key is supplied (never commit it):
```bash
export TF_VAR_dd_api_key=<your Datadog API key>   # optional: TF_VAR_dd_site (default datadoghq.com)
./scripts/deploy.sh
```
Note: all three services share the one `service` name, per the requested tags.
