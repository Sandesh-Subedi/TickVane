# The whole environment, composed from the modules. envs/staging and envs/prod call this with different sizes.

terraform {
  required_providers {
    aws       = { source = "hashicorp/aws", version = "~> 6.0" }
    helm      = { source = "hashicorp/helm", version = "~> 3.0" }
    timescale = { source = "timescale/timescale", version = "~> 2.0" }
    random    = { source = "hashicorp/random", version = "~> 3.6" }
  }
}

variable "env" { type = string }
variable "region" { type = string }
variable "github_repository" { type = string }
variable "github_environment" { type = string }
variable "create_github_oidc_provider" {
  type    = bool
  default = true
}
variable "app_domain" { type = string }
variable "api_domain" { type = string }
variable "app_certificate_arn" { type = string }
variable "admin_role_arns" {
  type    = list(string)
  default = []
}
variable "eks_public_endpoint_cidrs" {
  type    = list(string)
  default = []
}
variable "alert_email" {
  type    = string
  default = ""
}
variable "sizing" {
  type = object({
    single_nat_gateway  = bool
    node_instance_types = list(string)
    node_min            = number
    node_max            = number
    msk_instance_type   = string
    msk_volume_gb       = number
    db_milli_cpu        = number
    db_memory_gb        = number
    db_ha_replicas      = number
    cognito_tier        = string
  })
}

locals {
  name = "marketintel-${var.env}"
  tags = {
    Project     = "marketintel"
    Environment = var.env
    ManagedBy   = "terraform"
    Repository  = var.github_repository
  }
}

module "network" {
  source             = "../network"
  name               = local.name
  single_nat_gateway = var.sizing.single_nat_gateway
  tags               = local.tags
}

module "eks" {
  source                = "../eks"
  name                  = local.name
  vpc_id                = module.network.vpc_id
  private_subnet_ids    = module.network.private_subnet_ids
  node_instance_types   = var.sizing.node_instance_types
  node_min              = var.sizing.node_min
  node_max              = var.sizing.node_max
  public_endpoint_cidrs = var.eks_public_endpoint_cidrs
  admin_role_arns       = concat(var.admin_role_arns, [module.github_oidc.role_arn])
  tags                  = local.tags
}

module "observability" {
  source      = "../observability"
  name        = local.name
  alert_email = var.alert_email
  tags        = local.tags
}

module "msk" {
  source                    = "../msk"
  alerts_topic_arn          = module.observability.alerts_topic_arn
  name                      = local.name
  vpc_id                    = module.network.vpc_id
  subnet_ids                = module.network.private_subnet_ids
  client_security_group_ids = [module.eks.node_security_group_id]
  broker_instance_type      = var.sizing.msk_instance_type
  broker_volume_gb          = var.sizing.msk_volume_gb
  tags                      = local.tags
}

module "timescale" {
  source               = "../timescale"
  name                 = local.name
  region               = var.region
  milli_cpu            = var.sizing.db_milli_cpu
  memory_gb            = var.sizing.db_memory_gb
  ha_replicas          = var.sizing.db_ha_replicas
  peer_vpc_id          = module.network.vpc_id
  peer_vpc_cidr        = module.network.vpc_cidr
  peer_route_table_ids = module.network.private_route_table_ids
  tags                 = local.tags
}

module "cognito" {
  source        = "../cognito"
  name          = local.name
  domain_prefix = local.name
  callback_urls = ["https://${var.app_domain}/"]
  logout_urls   = ["https://${var.app_domain}/"]
  tier          = var.sizing.cognito_tier
  tags          = local.tags
}

module "ecr" {
  source = "../ecr"
  tags   = local.tags
}

module "edge" {
  source              = "../edge"
  name                = local.name
  app_domain          = var.app_domain
  api_origin          = "https://${var.api_domain}"
  acm_certificate_arn = var.app_certificate_arn
  cognito_domain      = module.cognito.hosted_ui_domain
  tags                = local.tags
}

module "secrets" {
  source                   = "../secrets"
  prefix                   = "marketintel/${var.env}"
  writer_connection_string = module.timescale.writer_connection_string
  reader_connection_string = module.timescale.reader_connection_string
  flyway                   = {
    url             = module.timescale.flyway_jdbc_url
    admin_user      = module.timescale.admin_username
    admin_password  = module.timescale.admin_password
    writer_password = module.timescale.writer_password
    reader_password = module.timescale.reader_password
  }
  msk_scram_secret_arn = module.msk.scram_secret_arn
  tags                 = local.tags
}

module "github_oidc" {
  source                      = "../github_oidc"
  name                        = local.name
  github_repository           = var.github_repository
  github_environment          = var.github_environment
  create_oidc_provider        = var.create_github_oidc_provider
  ecr_repository_arns         = module.ecr.repository_arns
  spa_bucket_arn              = module.edge.spa_bucket_arn
  cloudfront_distribution_arn = module.edge.cloudfront_distribution_arn
  eks_cluster_arn             = "arn:aws:eks:${var.region}:${data.aws_caller_identity.current.account_id}:cluster/${local.name}"
  tags                        = local.tags
}

data "aws_caller_identity" "current" {}

module "addons" {
  source                      = "../addons"
  cluster_name                = module.eks.cluster_name
  vpc_id                      = module.network.vpc_id
  region                      = var.region
  secret_arns                 = module.secrets.secret_arns
  secrets_kms_key_arns        = [module.secrets.kms_key_arn, module.msk.kms_key_arn]
  prometheus_remote_write_url = module.observability.remote_write_url
  tags                        = local.tags
}

# ---------------- Outputs consumed by CI/CD (GitHub environment variables) ----------------
output "cluster_name" { value = module.eks.cluster_name }
output "cluster_endpoint" { value = module.eks.cluster_endpoint }
output "cluster_certificate_authority_data" { value = module.eks.cluster_certificate_authority_data }
output "deploy_role_arn" { value = module.github_oidc.role_arn }
output "ecr_repositories" { value = module.ecr.repository_urls }
output "spa_bucket" { value = module.edge.spa_bucket }
output "cloudfront_distribution_id" { value = module.edge.cloudfront_distribution_id }
output "cloudfront_domain" { value = module.edge.cloudfront_domain }
output "api_waf_arn" { value = module.edge.api_waf_arn }
output "kafka_bootstrap_brokers" { value = module.msk.bootstrap_brokers_sasl_scram }
output "oidc_issuer" { value = module.cognito.issuer }
output "oidc_spa_client_id" { value = module.cognito.spa_client_id }
output "oidc_required_scope" { value = module.cognito.required_scope }
