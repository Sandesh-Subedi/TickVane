variable "region" {
  type    = string
  default = "us-east-1"
}
variable "github_repository" {
  type    = string
  default = "Sandesh-Subedi/market-intelligence-platform"
}
variable "create_github_oidc_provider" {
  type        = bool
  default     = true
  description = "Set false in the second environment if staging and prod share an AWS account."
}
variable "app_domain" { type = string }
variable "api_domain" { type = string }
variable "app_certificate_arn" {
  type        = string
  description = "ACM certificate (us-east-1) for app_domain."
}
variable "admin_role_arns" {
  type    = list(string)
  default = []
}
variable "eks_public_endpoint_cidrs" {
  type    = list(string)
  default = []
}
variable "alert_email" {
  type        = string
  default     = ""
  description = "Where alerts are emailed (confirm the SNS subscription email after apply)."
}
