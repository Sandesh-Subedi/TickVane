# Amazon Cognito user pool for end users. The SPA is a public client using Authorization Code + PKCE
# (no client secret). The API is a resource server exposing the "market-data.read" scope.

variable "name" { type = string }
variable "domain_prefix" {
  type        = string
  description = "Hosted UI prefix: https://<prefix>.auth.<region>.amazoncognito.com"
}
variable "callback_urls" { type = list(string) }
variable "logout_urls" { type = list(string) }
variable "tier" {
  type        = string
  default     = "ESSENTIALS"
  description = "LITE | ESSENTIALS | PLUS. PLUS adds threat protection (compromised credentials, adaptive auth)."
}
variable "tags" {
  type    = map(string)
  default = {}
}

resource "aws_cognito_user_pool" "this" {
  name                = var.name
  user_pool_tier      = var.tier
  deletion_protection = "ACTIVE"

  username_attributes      = ["email"]
  auto_verified_attributes = ["email"]

  mfa_configuration = "OPTIONAL"
  software_token_mfa_configuration {
    enabled = true
  }

  password_policy {
    minimum_length                   = 12
    require_lowercase                = true
    require_uppercase                = true
    require_numbers                  = true
    require_symbols                  = false
    temporary_password_validity_days = 3
  }

  account_recovery_setting {
    recovery_mechanism {
      name     = "verified_email"
      priority = 1
    }
  }

  dynamic "user_pool_add_ons" {
    for_each = var.tier == "PLUS" ? [1] : []
    content {
      advanced_security_mode = "ENFORCED"
    }
  }

  tags = var.tags
}

resource "aws_cognito_resource_server" "api" {
  user_pool_id = aws_cognito_user_pool.this.id
  identifier   = "market-intel-api"
  name         = "Market Intelligence API"

  scope {
    scope_name        = "market-data.read"
    scope_description = "Read market data (history and live stream)"
  }
}

resource "aws_cognito_user_pool_client" "spa" {
  name         = "${var.name}-spa"
  user_pool_id = aws_cognito_user_pool.this.id

  generate_secret                      = false
  allowed_oauth_flows_user_pool_client = true
  allowed_oauth_flows                  = ["code"]
  allowed_oauth_scopes                 = ["openid", "email", "${aws_cognito_resource_server.api.identifier}/market-data.read"]
  supported_identity_providers         = ["COGNITO"]
  callback_urls                        = var.callback_urls
  logout_urls                          = var.logout_urls

  explicit_auth_flows           = ["ALLOW_REFRESH_TOKEN_AUTH", "ALLOW_USER_SRP_AUTH"]
  prevent_user_existence_errors = "ENABLED"
  enable_token_revocation       = true

  access_token_validity  = 60
  id_token_validity      = 60
  refresh_token_validity = 30
  token_validity_units {
    access_token  = "minutes"
    id_token      = "minutes"
    refresh_token = "days"
  }
}

resource "aws_cognito_user_pool_domain" "this" {
  domain       = var.domain_prefix
  user_pool_id = aws_cognito_user_pool.this.id
}

data "aws_region" "current" {}

output "issuer" { value = "https://cognito-idp.${data.aws_region.current.region}.amazonaws.com/${aws_cognito_user_pool.this.id}" }
output "spa_client_id" { value = aws_cognito_user_pool_client.spa.id }
output "required_scope" { value = "${aws_cognito_resource_server.api.identifier}/market-data.read" }
output "hosted_ui_domain" { value = "${aws_cognito_user_pool_domain.this.domain}.auth.${data.aws_region.current.region}.amazoncognito.com" }
