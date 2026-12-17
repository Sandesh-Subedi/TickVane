terraform {
  required_version = ">= 1.10.0"
  required_providers {
    aws       = { source = "hashicorp/aws", version = "~> 6.0" }
    helm      = { source = "hashicorp/helm", version = "~> 3.0" }
    timescale = { source = "timescale/timescale", version = "~> 2.0" }
    random    = { source = "hashicorp/random", version = "~> 3.6" }
  }

  # Bucket comes from infra/terraform/bootstrap. Pass it at init:
  #   terraform init -backend-config="bucket=<state_bucket>"
  backend "s3" {
    key          = "marketintel/staging/terraform.tfstate"
    region       = "us-east-1"
    encrypt      = true
    use_lockfile = true
  }
}

provider "aws" {
  region = var.region
  default_tags {
    tags = { Project = "marketintel", Environment = "staging" }
  }
}

# Credentials via env vars: TIMESCALE_PROJECT_ID, TIMESCALE_ACCESS_KEY, TIMESCALE_SECRET_KEY.
provider "timescale" {}

provider "helm" {
  kubernetes = {
    host                   = module.stack.cluster_endpoint
    cluster_ca_certificate = base64decode(module.stack.cluster_certificate_authority_data)
    exec                   = {
      api_version = "client.authentication.k8s.io/v1beta1"
      command     = "aws"
      args        = ["eks", "get-token", "--cluster-name", module.stack.cluster_name, "--region", var.region]
    }
  }
}

module "stack" {
  source = "../../modules/stack"

  env                         = "staging"
  region                      = var.region
  github_repository           = var.github_repository
  github_environment          = "staging"
  create_github_oidc_provider = var.create_github_oidc_provider
  app_domain                  = var.app_domain
  api_domain                  = var.api_domain
  app_certificate_arn         = var.app_certificate_arn
  admin_role_arns             = var.admin_role_arns
  eks_public_endpoint_cidrs   = var.eks_public_endpoint_cidrs
  alert_email                 = var.alert_email
  sizing                      = local.sizing
}

output "stack" {
  value = module.stack
}
