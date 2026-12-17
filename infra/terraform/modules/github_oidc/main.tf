# Keyless CI/CD: GitHub Actions exchanges its OIDC token for short-lived AWS credentials.
# Trust is pinned to ONE repository and ONE GitHub environment, so a fork or another branch cannot deploy.

variable "name" { type = string }
variable "github_repository" {
  type        = string
  description = "owner/repo, e.g. Sandesh-Subedi/market-intelligence-platform"
}
variable "github_environment" {
  type        = string
  description = "GitHub Environment name allowed to assume the role (staging | production)."
}
variable "create_oidc_provider" {
  type        = bool
  default     = true
  description = "Only one GitHub OIDC provider may exist per AWS account."
}
variable "ecr_repository_arns" { type = list(string) }
variable "spa_bucket_arn" { type = string }
variable "cloudfront_distribution_arn" { type = string }
variable "eks_cluster_arn" { type = string }
variable "tags" {
  type    = map(string)
  default = {}
}

data "aws_caller_identity" "current" {}

resource "aws_iam_openid_connect_provider" "github" {
  count           = var.create_oidc_provider ? 1 : 0
  url             = "https://token.actions.githubusercontent.com"
  client_id_list  = ["sts.amazonaws.com"]
  thumbprint_list = ["6938fd4d98bab03faadb97b34396831e3780aea1"] # ignored by AWS for GitHub, but required by the API
  tags            = var.tags
}

locals {
  provider_arn = var.create_oidc_provider ? aws_iam_openid_connect_provider.github[0].arn : "arn:aws:iam::${data.aws_caller_identity.current.account_id}:oidc-provider/token.actions.githubusercontent.com"
}

resource "aws_iam_role" "deploy" {
  name               = "${var.name}-github-deploy"
  assume_role_policy = jsonencode({
    Version   = "2012-10-17"
    Statement = [{
      Effect    = "Allow"
      Principal = { Federated = local.provider_arn }
      Action    = "sts:AssumeRoleWithWebIdentity"
      Condition = {
        StringEquals = {
          "token.actions.githubusercontent.com:aud" = "sts.amazonaws.com"
          "token.actions.githubusercontent.com:sub" = "repo:${var.github_repository}:environment:${var.github_environment}"
        }
      }
    }]
  })
  max_session_duration = 3600
  tags                 = var.tags
}

resource "aws_iam_role_policy" "deploy" {
  name   = "deploy"
  role   = aws_iam_role.deploy.id
  policy = jsonencode({
    Version   = "2012-10-17"
    Statement = [
      { Effect = "Allow", Action = ["ecr:GetAuthorizationToken"], Resource = "*" },
      {
        Effect = "Allow"
        Action = [
          "ecr:BatchCheckLayerAvailability", "ecr:BatchGetImage", "ecr:CompleteLayerUpload",
          "ecr:InitiateLayerUpload", "ecr:PutImage", "ecr:UploadLayerPart", "ecr:DescribeImages",
        ]
        Resource = var.ecr_repository_arns
      },
      { Effect = "Allow", Action = ["s3:ListBucket"], Resource = var.spa_bucket_arn },
      { Effect = "Allow", Action = ["s3:PutObject", "s3:DeleteObject", "s3:GetObject"], Resource = "${var.spa_bucket_arn}/*" },
      { Effect = "Allow", Action = ["cloudfront:CreateInvalidation"], Resource = var.cloudfront_distribution_arn },
      { Effect = "Allow", Action = ["eks:DescribeCluster"], Resource = var.eks_cluster_arn },
    ]
  })
}

output "role_arn" { value = aws_iam_role.deploy.arn }
