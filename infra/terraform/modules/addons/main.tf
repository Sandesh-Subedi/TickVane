# Cluster add-ons installed with Helm, each with least-privilege IAM via EKS Pod Identity:
#  - AWS Load Balancer Controller (ALB for the gateway Ingress)
#  - External Secrets Operator (Secrets Manager -> Kubernetes Secrets)
#  - metrics-server (HPA)
#  - Kyverno (admission policies: signed images only, restricted pods)
#  - OpenTelemetry Collector (traces/metrics -> AWS X-Ray / Managed Prometheus)

terraform {
  required_providers {
    aws  = { source = "hashicorp/aws", version = "~> 6.0" }
    helm = { source = "hashicorp/helm", version = "~> 3.0" }
  }
}

variable "cluster_name" { type = string }
variable "vpc_id" { type = string }
variable "region" { type = string }
variable "secret_arns" { type = list(string) }
variable "secrets_kms_key_arns" { type = list(string) }
variable "prometheus_remote_write_url" {
  type    = string
  default = ""
}
variable "tags" {
  type    = map(string)
  default = {}
}

# ---------------- IAM via Pod Identity ----------------
module "lb_controller_identity" {
  source  = "terraform-aws-modules/eks-pod-identity/aws"
  version = "~> 2.0"

  name                            = "${var.cluster_name}-aws-lbc"
  attach_aws_lb_controller_policy = true
  associations                    = {
    this = { cluster_name = var.cluster_name, namespace = "kube-system", service_account = "aws-load-balancer-controller" }
  }
  tags = var.tags
}

module "external_secrets_identity" {
  source  = "terraform-aws-modules/eks-pod-identity/aws"
  version = "~> 2.0"

  name                                  = "${var.cluster_name}-external-secrets"
  attach_external_secrets_policy        = true
  external_secrets_secrets_manager_arns = var.secret_arns
  external_secrets_kms_key_arns         = var.secrets_kms_key_arns
  external_secrets_create_permission    = false
  associations                          = {
    this = { cluster_name = var.cluster_name, namespace = "external-secrets", service_account = "external-secrets" }
  }
  tags = var.tags
}

module "otel_identity" {
  source  = "terraform-aws-modules/eks-pod-identity/aws"
  version = "~> 2.0"

  name                 = "${var.cluster_name}-otel"
  attach_custom_policy = true
  policy_statements    = [{
    sid       = "TracesAndMetrics"
    actions   = ["xray:PutTraceSegments", "xray:PutTelemetryRecords", "aps:RemoteWrite", "logs:PutLogEvents", "logs:CreateLogStream", "logs:CreateLogGroup"]
    resources = ["*"]
  }]
  associations = {
    this = { cluster_name = var.cluster_name, namespace = "observability", service_account = "otel-collector" }
  }
  tags = var.tags
}

# ---------------- Helm releases ----------------
resource "helm_release" "aws_lb_controller" {
  name       = "aws-load-balancer-controller"
  repository = "https://aws.github.io/eks-charts"
  chart      = "aws-load-balancer-controller"
  version    = "1.14.0"
  namespace  = "kube-system"
  values     = [yamlencode({
    clusterName    = var.cluster_name
    region         = var.region
    vpcId          = var.vpc_id
    serviceAccount = { name = "aws-load-balancer-controller" }
    replicaCount   = 2
  })]
  depends_on = [module.lb_controller_identity]
}

resource "helm_release" "external_secrets" {
  name             = "external-secrets"
  repository       = "https://charts.external-secrets.io"
  chart            = "external-secrets"
  version          = "0.19.2"
  namespace        = "external-secrets"
  create_namespace = true
  values           = [yamlencode({
    serviceAccount = { name = "external-secrets" }
    installCRDs    = true
  })]
  depends_on = [module.external_secrets_identity]
}

resource "helm_release" "metrics_server" {
  name       = "metrics-server"
  repository = "https://kubernetes-sigs.github.io/metrics-server/"
  chart      = "metrics-server"
  version    = "3.13.0"
  namespace  = "kube-system"
}

resource "helm_release" "kyverno" {
  name             = "kyverno"
  repository       = "https://kyverno.github.io/kyverno/"
  chart            = "kyverno"
  version          = "3.5.2"
  namespace        = "kyverno"
  create_namespace = true
  values           = [yamlencode({
    admissionController = { replicas = 3 }
  })]
}

resource "helm_release" "otel_collector" {
  name             = "otel-collector"
  repository       = "https://open-telemetry.github.io/opentelemetry-helm-charts"
  chart            = "opentelemetry-collector"
  version          = "0.131.0"
  namespace        = "observability"
  create_namespace = true
  values           = [templatefile("${path.module}/../../../../deploy/observability/otel-collector-values.yaml", {
    region                      = var.region
    cluster_name                = var.cluster_name
    prometheus_remote_write_url = var.prometheus_remote_write_url
  })]
  depends_on = [module.otel_identity]
}
