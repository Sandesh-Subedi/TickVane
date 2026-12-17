# Managed TimescaleDB (Timescale Cloud, which runs on AWS) in the same region, reached privately over
# VPC peering. RDS/Aurora cannot be used: they do not support the TimescaleDB extension's full feature set.
#
# NOTE: Timescale (now "Tiger Data") evolves this provider quickly; run `terraform plan` and check the
# provider docs for your version if an attribute is renamed.

terraform {
  required_providers {
    aws       = { source = "hashicorp/aws", version = "~> 6.0" }
    timescale = { source = "timescale/timescale", version = "~> 2.0" }
    random    = { source = "hashicorp/random", version = "~> 3.6" }
  }
}

variable "name" { type = string }
variable "region" { type = string }
variable "milli_cpu" {
  type    = number
  default = 2000
}
variable "memory_gb" {
  type    = number
  default = 8
}
variable "ha_replicas" {
  type        = number
  default     = 1
  description = "Synchronous HA replicas for automatic failover. 0 in staging."
}
variable "timescale_vpc_cidr" {
  type    = string
  default = "10.90.0.0/19"
}
variable "peer_vpc_id" { type = string }
variable "peer_vpc_cidr" { type = string }
variable "peer_route_table_ids" { type = list(string) }
variable "tags" {
  type    = map(string)
  default = {}
}

data "aws_caller_identity" "current" {}

resource "timescale_vpcs" "this" {
  name        = var.name
  cidr        = var.timescale_vpc_cidr
  region_code = var.region
}

resource "timescale_service" "this" {
  name        = var.name
  milli_cpu   = var.milli_cpu
  memory_gb   = var.memory_gb
  region_code = var.region
  ha_replicas = var.ha_replicas
  vpc_id      = timescale_vpcs.this.id

  lifecycle {
    prevent_destroy = true
  }
}

resource "timescale_peering_connection" "this" {
  peer_account_id  = data.aws_caller_identity.current.account_id
  peer_region_code = var.region
  peer_vpc_id      = var.peer_vpc_id
  timescale_vpc_id = timescale_vpcs.this.id
}

resource "aws_vpc_peering_connection_accepter" "this" {
  vpc_peering_connection_id = timescale_peering_connection.this.provisioned_id
  auto_accept               = true
  tags                      = merge(var.tags, { Name = "${var.name}-timescale" })
}

resource "aws_route" "to_timescale" {
  for_each                  = toset(var.peer_route_table_ids)
  route_table_id            = each.value
  destination_cidr_block    = var.timescale_vpc_cidr
  vpc_peering_connection_id = aws_vpc_peering_connection_accepter.this.id
}

# Application users get their own random passwords; Flyway creates them (V2 migration) from these values.
resource "random_password" "writer" {
  length  = 40
  special = false
}

resource "random_password" "reader" {
  length  = 40
  special = false
}

locals {
  host = timescale_service.this.hostname
  port = timescale_service.this.port
  db   = "tsdb"
}

output "host" { value = local.host }
output "port" { value = local.port }
output "admin_username" { value = timescale_service.this.username }
output "admin_password" {
  value     = timescale_service.this.password
  sensitive = true
}
output "writer_password" {
  value     = random_password.writer.result
  sensitive = true
}
output "reader_password" {
  value     = random_password.reader.result
  sensitive = true
}
output "writer_connection_string" {
  value     = "Host=${local.host};Port=${local.port};Database=${local.db};Username=marketintel_writer;Password=${random_password.writer.result};SSL Mode=VerifyFull;Maximum Pool Size=20"
  sensitive = true
}
output "reader_connection_string" {
  value     = "Host=${local.host};Port=${local.port};Database=${local.db};Username=marketintel_reader;Password=${random_password.reader.result};SSL Mode=VerifyFull;Maximum Pool Size=50"
  sensitive = true
}
output "flyway_jdbc_url" { value = "jdbc:postgresql://${local.host}:${local.port}/${local.db}?sslmode=verify-full" }
