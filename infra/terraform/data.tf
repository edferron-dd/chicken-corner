resource "random_password" "db" {
  length  = 24
  special = false
}

resource "random_password" "mq" {
  length  = 24
  special = false
}

# ---- PostgreSQL (persistence) ----
resource "aws_db_subnet_group" "main" {
  name       = "${local.prefix}-db"
  subnet_ids = aws_subnet.public[*].id
}

resource "aws_db_instance" "main" {
  identifier              = "${local.prefix}-db"
  engine                  = "postgres"
  engine_version          = "16"
  instance_class          = "db.t4g.micro"
  allocated_storage       = 20
  storage_type            = "gp3"
  storage_encrypted       = true
  db_name                 = "chickencorner"
  username                = "chicken"
  password                = random_password.db.result
  db_subnet_group_name    = aws_db_subnet_group.main.name
  vpc_security_group_ids  = [aws_security_group.data.id]
  publicly_accessible     = false
  skip_final_snapshot     = true
  backup_retention_period = 1
  apply_immediately       = true
}

# ---- Amazon MQ for RabbitMQ (messaging) ----
resource "aws_mq_broker" "rabbit" {
  broker_name                = "${local.prefix}-rabbit"
  engine_type                = "RabbitMQ"
  engine_version             = "3.13"
  host_instance_type         = "mq.m7g.medium"
  deployment_mode            = "SINGLE_INSTANCE"
  publicly_accessible        = false
  auto_minor_version_upgrade = true
  subnet_ids                 = [aws_subnet.public[0].id]
  security_groups            = [aws_security_group.data.id]

  user {
    username = "chicken"
    password = random_password.mq.result
  }
}

locals {
  mq_host = regex("^amqps://([^:/]+)", aws_mq_broker.rabbit.instances[0].endpoints[0])[0]
  db_conn = "Host=${aws_db_instance.main.address};Port=5432;Database=chickencorner;Username=chicken;Password=${random_password.db.result};SSL Mode=Require;Trust Server Certificate=true"
}

# ---- Secrets ----
resource "aws_secretsmanager_secret" "db" {
  name                    = "${local.prefix}/db-connection"
  recovery_window_in_days = 0
}
resource "aws_secretsmanager_secret_version" "db" {
  secret_id     = aws_secretsmanager_secret.db.id
  secret_string = local.db_conn
}

resource "aws_secretsmanager_secret" "mq" {
  name                    = "${local.prefix}/mq-password"
  recovery_window_in_days = 0
}
resource "aws_secretsmanager_secret_version" "mq" {
  secret_id     = aws_secretsmanager_secret.mq.id
  secret_string = random_password.mq.result
}

resource "aws_secretsmanager_secret" "dd_api_key" {
  count                   = local.enable_datadog ? 1 : 0
  name                    = "${local.prefix}/dd-api-key"
  recovery_window_in_days = 0
}
resource "aws_secretsmanager_secret_version" "dd_api_key" {
  count         = local.enable_datadog ? 1 : 0
  secret_id     = aws_secretsmanager_secret.dd_api_key[0].id
  secret_string = var.dd_api_key
}
