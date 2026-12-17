# EKS with managed node groups on Graviton (arm64: ~20% cheaper per vCPU), envelope-encrypted secrets,
# private API endpoint by default, and EKS Pod Identity for workload IAM (no static keys anywhere).

variable "name" { type = string }
variable "kubernetes_version" {
  type    = string
  default = "1.34"
}
variable "vpc_id" { type = string }
variable "private_subnet_ids" { type = list(string) }
variable "public_endpoint_cidrs" {
  type        = list(string)
  default     = []
  description = "CIDRs allowed to reach the public API endpoint (CI runners/VPN). Empty = private only."
}
variable "node_instance_types" {
  type    = list(string)
  default = ["m7g.large"]
}
variable "node_min" {
  type    = number
  default = 3
}
variable "node_max" {
  type    = number
  default = 30
}
variable "admin_role_arns" {
  type        = list(string)
  default     = []
  description = "IAM roles granted cluster-admin via EKS access entries (e.g. SSO admin role, deploy role)."
}
variable "tags" {
  type    = map(string)
  default = {}
}

module "eks" {
  source  = "terraform-aws-modules/eks/aws"
  version = "~> 21.0"

  name               = var.name
  kubernetes_version = var.kubernetes_version
  vpc_id             = var.vpc_id
  subnet_ids         = var.private_subnet_ids

  endpoint_private_access      = true
  endpoint_public_access       = length(var.public_endpoint_cidrs) > 0
  endpoint_public_access_cidrs = var.public_endpoint_cidrs

  enable_irsa                              = false
  enable_cluster_creator_admin_permissions = false
  enabled_log_types                        = ["api", "audit", "authenticator"]

  addons = {
    coredns                = {}
    kube-proxy             = {}
    vpc-cni                = { before_compute = true }
    eks-pod-identity-agent = { before_compute = true }
    aws-ebs-csi-driver     = {}
  }

  eks_managed_node_groups = {
    general = {
      ami_type         = "AL2023_ARM_64_STANDARD"
      instance_types   = var.node_instance_types
      min_size         = var.node_min
      max_size         = var.node_max
      desired_size     = var.node_min
      metadata_options = {
        http_tokens                 = "required" # IMDSv2 only
        http_put_response_hop_limit = 1          # pods cannot reach node credentials
      }
      labels = { workload = "general" }
    }
  }

  access_entries = {
    for i, arn in var.admin_role_arns : "admin-${i}" => {
      principal_arn       = arn
      policy_associations = {
        admin = {
          policy_arn   = "arn:aws:eks::aws:cluster-access-policy/AmazonEKSClusterAdminPolicy"
          access_scope = { type = "cluster" }
        }
      }
    }
  }

  tags = var.tags
}

output "cluster_name" { value = module.eks.cluster_name }
output "cluster_endpoint" { value = module.eks.cluster_endpoint }
output "cluster_certificate_authority_data" { value = module.eks.cluster_certificate_authority_data }
output "node_security_group_id" { value = module.eks.node_security_group_id }
output "cluster_security_group_id" { value = module.eks.cluster_security_group_id }
