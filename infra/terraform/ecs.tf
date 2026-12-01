resource "aws_ecr_repository" "svc" {
  for_each             = toset(["web", "order-processor", "loyalty"])
  name                 = "${local.prefix}/${each.key}"
  force_delete         = true
  image_tag_mutability = "MUTABLE"
  image_scanning_configuration { scan_on_push = true }
}

resource "aws_cloudwatch_log_group" "ecs" {
  name              = "/ecs/${local.prefix}"
  retention_in_days = 7
}

resource "aws_ecs_cluster" "main" {
  name = local.prefix
  setting {
    name  = "containerInsights"
    value = "enabled"
  }
}

data "aws_iam_policy_document" "ecs_assume" {
  statement {
    actions = ["sts:AssumeRole"]
    principals {
      type        = "Service"
      identifiers = ["ecs-tasks.amazonaws.com"]
    }
  }
}

resource "aws_iam_role" "exec" {
  name               = "${local.prefix}-ecs-exec"
  assume_role_policy = data.aws_iam_policy_document.ecs_assume.json
}
resource "aws_iam_role_policy_attachment" "exec" {
  role       = aws_iam_role.exec.name
  policy_arn = "arn:aws:iam::aws:policy/service-role/AmazonECSTaskExecutionRolePolicy"
}
resource "aws_iam_role_policy" "exec_secrets" {
  role = aws_iam_role.exec.id
  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Effect   = "Allow"
      Action   = ["secretsmanager:GetSecretValue"]
      Resource = concat([aws_secretsmanager_secret.db.arn, aws_secretsmanager_secret.mq.arn], aws_secretsmanager_secret.dd_api_key[*].arn)
    }]
  })
}
resource "aws_iam_role" "task" {
  name               = "${local.prefix}-ecs-task"
  assume_role_policy = data.aws_iam_policy_document.ecs_assume.json
}

locals {
  services = {
    web = {
      project = "ChickenCorner.Web", cpu = 512, memory = 1024, port = 8080, count = 2
    }
    "order-processor" = {
      project = "ChickenCorner.OrderProcessor", cpu = 512, memory = 1024, port = null, count = 1 # single replica: in-memory scheduler
    }
    loyalty = {
      project = "ChickenCorner.Loyalty", cpu = 512, memory = 1024, port = null, count = 1
    }
  }
  common_env = [
    { name = "RabbitMq__Host", value = local.mq_host },
    { name = "RabbitMq__Port", value = "5671" },
    { name = "RabbitMq__UseSsl", value = "true" },
    { name = "RabbitMq__Username", value = "chicken" },
    { name = "DOTNET_ENVIRONMENT", value = "Production" },
    { name = "ASPNETCORE_ENVIRONMENT", value = "Production" },
    # Datadog unified service tagging; the tracer reports to the agent sidecar on localhost:8126.
    { name = "DD_SERVICE", value = var.dd_service },
    { name = "DD_ENV", value = var.dd_env },
    { name = "DD_VERSION", value = var.dd_version },
    { name = "DD_TAGS", value = "team:${var.dd_team}" },
    { name = "DD_AGENT_HOST", value = "localhost" },
  ]
  dd_agent_container = local.enable_datadog ? [{
    name      = "datadog-agent"
    image     = "public.ecr.aws/datadog/agent:latest"
    essential = false
    cpu       = 128
    memory    = 256
    environment = [
      { name = "ECS_FARGATE", value = "true" },
      { name = "DD_SITE", value = var.dd_site },
      { name = "DD_APM_ENABLED", value = "true" },
      { name = "DD_APM_NON_LOCAL_TRAFFIC", value = "false" },
      { name = "DD_ENV", value = var.dd_env },
      { name = "DD_TAGS", value = "team:${var.dd_team} service:${var.dd_service}" },
    ]
    secrets = [{ name = "DD_API_KEY", valueFrom = aws_secretsmanager_secret.dd_api_key[0].arn }]
    logConfiguration = {
      logDriver = "awslogs"
      options = {
        awslogs-group         = aws_cloudwatch_log_group.ecs.name
        awslogs-region        = var.region
        awslogs-stream-prefix = "datadog-agent"
      }
    }
  }] : []
  common_secrets = [
    { name = "RabbitMq__Password", valueFrom = aws_secretsmanager_secret.mq.arn },
    { name = "ConnectionStrings__Default", valueFrom = aws_secretsmanager_secret.db.arn },
  ]
}

resource "aws_ecs_task_definition" "svc" {
  for_each                 = local.services
  family                   = "${local.prefix}-${each.key}"
  requires_compatibilities = ["FARGATE"]
  network_mode             = "awsvpc"
  cpu                      = each.value.cpu
  memory                   = each.value.memory
  execution_role_arn       = aws_iam_role.exec.arn
  task_role_arn            = aws_iam_role.task.arn

  runtime_platform {
    operating_system_family = "LINUX"
    cpu_architecture        = "ARM64"
  }

<<<<<<< HEAD
  container_definitions = jsonencode(concat([{
=======
  container_definitions = jsonencode([{
>>>>>>> main
    name         = each.key
    image        = "${aws_ecr_repository.svc[each.key].repository_url}:${var.image_tag}"
    essential    = true
    portMappings = each.value.port == null ? [] : [{ containerPort = each.value.port, protocol = "tcp" }]
    environment  = local.common_env
    secrets      = local.common_secrets
    logConfiguration = {
      logDriver = "awslogs"
      options = {
        awslogs-group         = aws_cloudwatch_log_group.ecs.name
        awslogs-region        = var.region
        awslogs-stream-prefix = each.key
      }
    }
  }], local.dd_agent_container))
}

resource "aws_lb" "web" {
  name               = "${local.prefix}-alb"
  load_balancer_type = "application"
  security_groups    = [aws_security_group.alb.id]
  subnets            = aws_subnet.public[*].id
}

resource "aws_lb_target_group" "web" {
  name        = "${local.prefix}-web"
  port        = 8080
  protocol    = "HTTP"
  target_type = "ip"
  vpc_id      = aws_vpc.main.id
  health_check {
    path    = "/health"
    matcher = "200"
  }
}

resource "aws_lb_listener" "http" {
  load_balancer_arn = aws_lb.web.arn
  port              = 80
  protocol          = "HTTP"
  default_action {
    type             = "forward"
    target_group_arn = aws_lb_target_group.web.arn
  }
}

resource "aws_ecs_service" "svc" {
  for_each                           = local.services
  name                               = each.key
  cluster                            = aws_ecs_cluster.main.id
  task_definition                    = aws_ecs_task_definition.svc[each.key].arn
  desired_count                      = each.value.count
  launch_type                        = "FARGATE"
  propagate_tags                     = "SERVICE"
  enable_ecs_managed_tags            = true
  health_check_grace_period_seconds  = each.key == "web" ? 90 : null
  deployment_minimum_healthy_percent = each.key == "web" ? 100 : 0
  deployment_maximum_percent         = each.key == "web" ? 200 : 100

  network_configuration {
    subnets          = aws_subnet.public[*].id
    security_groups  = [aws_security_group.ecs.id]
    assign_public_ip = true
  }

  dynamic "load_balancer" {
    for_each = each.key == "web" ? [1] : []
    content {
      target_group_arn = aws_lb_target_group.web.arn
      container_name   = "web"
      container_port   = 8080
    }
  }

  depends_on = [aws_lb_listener.http, aws_iam_role_policy.exec_secrets]
}

output "site_url" { value = "http://${aws_lb.web.dns_name}" }
output "ecr_registry" { value = "${data.aws_caller_identity.me.account_id}.dkr.ecr.${var.region}.amazonaws.com" }
output "mq_endpoint" { value = aws_mq_broker.rabbit.instances[0].endpoints[0] }
output "mq_console" { value = aws_mq_broker.rabbit.instances[0].console_url }
output "db_endpoint" { value = aws_db_instance.main.address }
