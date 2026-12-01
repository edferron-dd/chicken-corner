# ---- Datadog Synthetics private location worker (ecomm-demo) on EC2 ----
# Created only once the worker config file exists. Generate it in Datadog:
#   Synthetics > Settings > Private Locations > Add Private Location (name: ecomm-demo)
# then save the downloaded JSON as infra/terraform/private-location-worker-config.json
# (gitignored; it holds the location's keys).
variable "private_location_config_file" { default = "private-location-worker-config.json" }
variable "private_location_instance_type" { default = "t3.medium" }

locals {
  private_location_enabled = fileexists("${path.module}/${var.private_location_config_file}")
  required_tags = {
    ts_creator = var.ts_creator
    ts_purpose = var.ts_purpose
    ts_team    = var.ts_team
  }
}

data "aws_ssm_parameter" "al2023" {
  count = local.private_location_enabled ? 1 : 0
  name  = "/aws/service/ami-amazon-linux-latest/al2023-ami-kernel-default-x86_64"
}

resource "aws_secretsmanager_secret" "private_location" {
  count                   = local.private_location_enabled ? 1 : 0
  name                    = "${local.prefix}/synthetics-private-location-config"
  recovery_window_in_days = 0
}

resource "aws_secretsmanager_secret_version" "private_location" {
  count         = local.private_location_enabled ? 1 : 0
  secret_id     = aws_secretsmanager_secret.private_location[0].id
  secret_string = file("${path.module}/${var.private_location_config_file}")
}

data "aws_iam_policy_document" "ec2_assume" {
  statement {
    actions = ["sts:AssumeRole"]
    principals {
      type        = "Service"
      identifiers = ["ec2.amazonaws.com"]
    }
  }
}

resource "aws_iam_role" "private_location" {
  count              = local.private_location_enabled ? 1 : 0
  name               = "${local.prefix}-synthetics-worker"
  assume_role_policy = data.aws_iam_policy_document.ec2_assume.json
}

# Session Manager access instead of SSH
resource "aws_iam_role_policy_attachment" "private_location_ssm" {
  count      = local.private_location_enabled ? 1 : 0
  role       = aws_iam_role.private_location[0].name
  policy_arn = "arn:aws:iam::aws:policy/AmazonSSMManagedInstanceCore"
}

resource "aws_iam_role_policy" "private_location_secret" {
  count = local.private_location_enabled ? 1 : 0
  role  = aws_iam_role.private_location[0].id
  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Effect   = "Allow"
      Action   = ["secretsmanager:GetSecretValue"]
      Resource = [aws_secretsmanager_secret.private_location[0].arn]
    }]
  })
}

resource "aws_iam_instance_profile" "private_location" {
  count = local.private_location_enabled ? 1 : 0
  name  = "${local.prefix}-synthetics-worker"
  role  = aws_iam_role.private_location[0].name
}

resource "aws_security_group" "private_location" {
  count       = local.private_location_enabled ? 1 : 0
  name        = "${local.prefix}-synthetics-worker"
  description = "Synthetics private location worker (outbound only)"
  vpc_id      = aws_vpc.main.id
  egress {
    from_port   = 0
    to_port     = 0
    protocol    = "-1"
    cidr_blocks = ["0.0.0.0/0"]
  }
  tags = { Name = "${local.prefix}-synthetics-worker" }
}

resource "aws_instance" "private_location" {
  count                       = local.private_location_enabled ? 1 : 0
  ami                         = data.aws_ssm_parameter.al2023[0].value
  instance_type               = var.private_location_instance_type
  subnet_id                   = aws_subnet.public[0].id
  vpc_security_group_ids      = [aws_security_group.private_location[0].id]
  iam_instance_profile        = aws_iam_instance_profile.private_location[0].name
  associate_public_ip_address = true
  user_data_replace_on_change = true

  metadata_options {
    http_tokens = "required"
  }
  root_block_device {
    volume_type = "gp3"
    volume_size = 20
    encrypted   = true
  }
  # default_tags do not reach the root volume, so tag it explicitly
  volume_tags = merge(local.required_tags, { Name = "ecomm-demo-private-location" })

  user_data = <<-EOT
    #!/bin/bash
    set -euxo pipefail
    dnf install -y docker
    systemctl enable --now docker
    mkdir -p /etc/datadog
    aws secretsmanager get-secret-value --region ${var.region} \
      --secret-id ${aws_secretsmanager_secret.private_location[0].arn} \
      --query SecretString --output text > /etc/datadog/synthetics-check-runner.json
    # the worker container runs as a non-root user and must be able to read the file
    chmod 644 /etc/datadog/synthetics-check-runner.json
    docker run -d --restart unless-stopped --name ecomm-demo-private-location \
      -v /etc/datadog/synthetics-check-runner.json:/etc/datadog/synthetics-check-runner.json:ro \
      gcr.io/datadoghq/synthetics-private-location-worker:latest
  EOT

  tags = { Name = "ecomm-demo-private-location" }
}

# Tests reach the internet-facing ALB through its public address, so the worker's
# stable public IP (a /32, which the account guardrail permits) goes on the ALB allow-list.
resource "aws_eip" "private_location" {
  count    = local.private_location_enabled ? 1 : 0
  domain   = "vpc"
  instance = aws_instance.private_location[0].id
  tags     = { Name = "ecomm-demo-private-location" }
}

output "private_location_worker_ip" {
  value = local.private_location_enabled ? aws_eip.private_location[0].public_ip : null
}
