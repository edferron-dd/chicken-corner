terraform {
  required_version = ">= 1.5"
  required_providers {
    aws    = { source = "hashicorp/aws", version = "~> 5.80" }
    random = { source = "hashicorp/random", version = "~> 3.6" }
  }
}

provider "aws" {
  region  = var.region
  profile = var.aws_profile

  # Required tags: applied to every taggable resource created by this stack.
  default_tags {
    tags = {
      ts_creator = var.ts_creator
      ts_purpose = var.ts_purpose
      ts_team    = var.ts_team
    }
  }
}

variable "region" { default = "us-east-1" }
variable "aws_profile" { default = "ec2-demo" }
variable "ts_creator" { default = "ed.ferron@datadoghq.com" }
variable "ts_purpose" { default = "customer_demo" }
variable "ts_team" { default = "psa" }
variable "name" { default = "chickencorner" }
variable "image_tag" { default = "latest" }

# Who may reach the ALB on port 80. Open 0.0.0.0/0 is auto-revoked by an account guardrail.
variable "allow_datadog_synthetics" { default = true }
variable "alb_ingress_cidrs" { default = ["10.0.0.0/8"] }

# ---- Datadog (unified service tagging + agent sidecar) ----
variable "dd_service" { default = "chicken-stop-demo" }
variable "dd_env" { default = "demo" }
variable "dd_version" { default = "1.0" }
variable "dd_team" { default = "web" }
variable "dd_site" { default = "datadoghq.com" }
# Supply via TF_VAR_dd_api_key; never commit it. When empty, the agent sidecar is omitted.
variable "dd_api_key" {
  type      = string
  default   = ""
  sensitive = true
}

locals {
  enable_datadog = var.dd_api_key != ""
}

data "aws_availability_zones" "available" { state = "available" }
data "aws_caller_identity" "me" {}

locals {
  azs    = slice(data.aws_availability_zones.available.names, 0, 2)
  prefix = var.name
}
