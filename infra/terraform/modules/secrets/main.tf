# Application secrets in AWS Secrets Manager. External Secrets Operator syncs them into Kubernetes;
# the key names match deploy/k8s/base/secrets.yaml.
#
# The Alpaca secret is created EMPTY: put the real key in through the AWS console/CLI so it never
# appears in Terraform state or CI logs:
#   aws secretsmanager put-secret-value --secret-id marketintel/<env>/alpaca \
#     --secret-string '{"key_id":"...","secret_key":"..."}'

variable "prefix" {
  type        = string
  description = "e.g. marketintel/prod"
}
variable "writer_connection_string" {
  type      = string
  sensitive = true
}
variable "reader_connection_string" {
  type      = string
  sensitive = true
}
variable "flyway" {
  type = object({
    url             = string
    admin_user      = string
    admin_password  = string
    writer_password = string
    reader_password = string
  })
  sensitive = true
}
variable "msk_scram_secret_arn" { type = string }
variable "tags" {
  type    = map(string)
  default = {}
}

resource "aws_kms_key" "secrets" {
  description         = "${var.prefix} application secrets"
  enable_key_rotation = true
  tags                = var.tags
}

resource "aws_secretsmanager_secret" "timescale" {
  name       = "${var.prefix}/timescale"
  kms_key_id = aws_kms_key.secrets.arn
  tags       = var.tags
}

resource "aws_secretsmanager_secret_version" "timescale" {
  secret_id     = aws_secretsmanager_secret.timescale.id
  secret_string = jsonencode({
    writer_connection_string = var.writer_connection_string
    reader_connection_string = var.reader_connection_string
    flyway_url               = var.flyway.url
    flyway_user              = var.flyway.admin_user
    flyway_password          = var.flyway.admin_password
    writer_password          = var.flyway.writer_password
    reader_password          = var.flyway.reader_password
  })
}

resource "aws_secretsmanager_secret" "alpaca" {
  name       = "${var.prefix}/alpaca"
  kms_key_id = aws_kms_key.secrets.arn
  tags       = var.tags
}

output "secret_arns" {
  value = [aws_secretsmanager_secret.timescale.arn, aws_secretsmanager_secret.alpaca.arn, var.msk_scram_secret_arn]
}
output "kms_key_arn" { value = aws_kms_key.secrets.arn }
