resource "aws_vpc" "main" {
  cidr_block           = "10.77.0.0/16"
  enable_dns_hostnames = true
  enable_dns_support   = true
  tags                 = { Name = "${local.prefix}-vpc" }
}

resource "aws_internet_gateway" "igw" {
  vpc_id = aws_vpc.main.id
  tags   = { Name = "${local.prefix}-igw" }
}

resource "aws_subnet" "public" {
  count                   = 2
  vpc_id                  = aws_vpc.main.id
  cidr_block              = cidrsubnet(aws_vpc.main.cidr_block, 8, count.index)
  availability_zone       = local.azs[count.index]
  map_public_ip_on_launch = true
  tags                    = { Name = "${local.prefix}-public-${count.index}" }
}

resource "aws_route_table" "public" {
  vpc_id = aws_vpc.main.id
  route {
    cidr_block = "0.0.0.0/0"
    gateway_id = aws_internet_gateway.igw.id
  }
  tags = { Name = "${local.prefix}-public" }
}

resource "aws_route_table_association" "public" {
  count          = 2
  subnet_id      = aws_subnet.public[count.index].id
  route_table_id = aws_route_table.public.id
}

resource "aws_security_group" "alb" {
  name        = "${local.prefix}-alb"
  description = "Public HTTP to the ALB"
  vpc_id      = aws_vpc.main.id
  ingress {
    from_port   = 80
    to_port     = 80
    protocol    = "tcp"
    cidr_blocks = concat(var.alb_ingress_cidrs, [for e in aws_eip.private_location : "${e.public_ip}/32"])
  }
  egress {
    from_port   = 0
    to_port     = 0
    protocol    = "-1"
    cidr_blocks = ["0.0.0.0/0"]
  }
  tags = { Name = "${local.prefix}-alb" }
}

resource "aws_security_group" "ecs" {
  name        = "${local.prefix}-ecs"
  description = "ECS tasks"
  vpc_id      = aws_vpc.main.id
  ingress {
    from_port       = 8080
    to_port         = 8080
    protocol        = "tcp"
    security_groups = [aws_security_group.alb.id]
  }
  egress {
    from_port   = 0
    to_port     = 0
    protocol    = "-1"
    cidr_blocks = ["0.0.0.0/0"]
  }
  tags = { Name = "${local.prefix}-ecs" }
}

resource "aws_security_group" "data" {
  name        = "${local.prefix}-data"
  description = "RDS and Amazon MQ, reachable only from ECS tasks"
  vpc_id      = aws_vpc.main.id
  ingress {
    from_port       = 5432
    to_port         = 5432
    protocol        = "tcp"
    security_groups = [aws_security_group.ecs.id]
  }
  ingress {
    from_port       = 5671
    to_port         = 5671
    protocol        = "tcp"
    security_groups = [aws_security_group.ecs.id]
  }
  tags = { Name = "${local.prefix}-data" }
}

# ---- Datadog Synthetics public locations ----
# Snapshot of https://ip-ranges.datadoghq.com/synthetics.json (refresh periodically).
# A security group holds 60 inbound rules by default, so the ranges are split
# across several SGs that are all attached to the ALB (an ALB can have up to 5).
# Only /32 ranges are used: an account guardrail (role security-config-enforce)
# revokes any wider ingress CIDR within seconds, so /29 blocks would just drift.
locals {
  synthetics_cidrs  = [for c in jsondecode(file("${path.module}/synthetics-ip-ranges.json")).synthetics.prefixes_ipv4 : c if endswith(c, "/32")]
  synthetics_chunks = chunklist(local.synthetics_cidrs, 50)
}

resource "aws_security_group" "alb_synthetics" {
  count       = var.allow_datadog_synthetics ? length(local.synthetics_chunks) : 0
  name        = "${local.prefix}-alb-synthetics-${count.index}"
  description = "HTTP from Datadog Synthetics public locations (part ${count.index + 1})"
  vpc_id      = aws_vpc.main.id
  ingress {
    from_port   = 80
    to_port     = 80
    protocol    = "tcp"
    cidr_blocks = local.synthetics_chunks[count.index]
    description = "Datadog Synthetics"
  }
  tags = { Name = "${local.prefix}-alb-synthetics-${count.index}" }
}

# ---- VPC flow logs (rejected traffic only) ----
# Shows source IPs that security groups block, e.g. Datadog Synthetics locations.
resource "aws_cloudwatch_log_group" "flow" {
  name              = "/vpc/${local.prefix}/flow-rejects"
  retention_in_days = 7
}

data "aws_iam_policy_document" "flow_assume" {
  statement {
    actions = ["sts:AssumeRole"]
    principals {
      type        = "Service"
      identifiers = ["vpc-flow-logs.amazonaws.com"]
    }
  }
}

resource "aws_iam_role" "flow" {
  name               = "${local.prefix}-vpc-flow-logs"
  assume_role_policy = data.aws_iam_policy_document.flow_assume.json
}

resource "aws_iam_role_policy" "flow" {
  role = aws_iam_role.flow.id
  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Effect   = "Allow"
      Action   = ["logs:CreateLogStream", "logs:PutLogEvents", "logs:DescribeLogStreams"]
      Resource = "${aws_cloudwatch_log_group.flow.arn}:*"
    }]
  })
}

resource "aws_flow_log" "rejects" {
  vpc_id                   = aws_vpc.main.id
  traffic_type             = "REJECT"
  log_destination_type     = "cloud-watch-logs"
  log_destination          = aws_cloudwatch_log_group.flow.arn
  iam_role_arn             = aws_iam_role.flow.arn
  max_aggregation_interval = 60
  tags                     = { Name = "${local.prefix}-flow-rejects" }
}
