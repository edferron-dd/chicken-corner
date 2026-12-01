#!/usr/bin/env bash
# Provision AWS (tagged ts_owner/ts_purpose/ts_team), build + push images, deploy to ECS.
set -euo pipefail
cd "$(dirname "$0")/.."
export AWS_PROFILE="${AWS_PROFILE:-ec2-demo}" AWS_REGION="${AWS_REGION:-us-east-1}"
TAG="${TAG:-$(date +%Y%m%d%H%M%S)}"
TF="terraform -chdir=infra/terraform"

[ -d infra/terraform/.terraform/providers ] || $TF init -input=false
# 1) ECR first so images have somewhere to go
$TF apply -input=false -auto-approve -target=aws_ecr_repository.svc
REGISTRY="$(aws sts get-caller-identity --query Account --output text).dkr.ecr.$AWS_REGION.amazonaws.com"
aws ecr get-login-password | docker login --username AWS --password-stdin "$REGISTRY"

# 2) Build (linux/arm64, matches the Fargate task definitions) and push
declare -A PROJECTS=( [web]=ChickenCorner.Web [order-processor]=ChickenCorner.OrderProcessor [loyalty]=ChickenCorner.Loyalty )
for svc in "${!PROJECTS[@]}"; do
  img="$REGISTRY/chickencorner/$svc:$TAG"
  docker build --platform linux/arm64 --build-arg PROJECT="${PROJECTS[$svc]}" -t "$img" .
  docker push "$img"
done

# 3) Everything else (VPC, RDS, Amazon MQ, ECS, ALB)
$TF apply -input=false -auto-approve -var "image_tag=$TAG"
echo "Site: $($TF output -raw site_url)"
