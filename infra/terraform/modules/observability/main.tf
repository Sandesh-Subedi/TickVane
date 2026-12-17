# Amazon Managed Prometheus (metrics + alert rules) with alerts routed to SNS (email/pager).
# The OTel Collector remote-writes here; rules come from deploy/observability/alert-rules.yaml.

variable "name" { type = string }
variable "alert_email" {
  type        = string
  default     = ""
  description = "Optional email subscribed to alerts. Wire PagerDuty/Opsgenie to the SNS topic for paging."
}
variable "tags" {
  type    = map(string)
  default = {}
}

resource "aws_prometheus_workspace" "this" {
  alias = var.name
  tags  = var.tags
}

resource "aws_prometheus_rule_group_namespace" "alerts" {
  name         = "marketintel"
  workspace_id = aws_prometheus_workspace.this.id
  data         = file("${path.module}/../../../../deploy/observability/alert-rules.yaml")
}

resource "aws_sns_topic" "alerts" {
  name              = "${var.name}-alerts"
  kms_master_key_id = "alias/aws/sns"
  tags              = var.tags
}

resource "aws_sns_topic_subscription" "email" {
  count     = var.alert_email == "" ? 0 : 1
  topic_arn = aws_sns_topic.alerts.arn
  protocol  = "email"
  endpoint  = var.alert_email
}

data "aws_iam_policy_document" "sns" {
  statement {
    actions   = ["sns:Publish"]
    resources = [aws_sns_topic.alerts.arn]
    principals {
      type        = "Service"
      identifiers = ["aps.amazonaws.com", "cloudwatch.amazonaws.com"]
    }
  }
}

resource "aws_sns_topic_policy" "alerts" {
  arn    = aws_sns_topic.alerts.arn
  policy = data.aws_iam_policy_document.sns.json
}

resource "aws_prometheus_alert_manager_definition" "this" {
  workspace_id = aws_prometheus_workspace.this.id
  definition   = <<-EOT
    alertmanager_config: |
      route:
        receiver: sns
        group_by: [alertname]
        group_wait: 30s
        group_interval: 5m
        repeat_interval: 4h
      receivers:
        - name: sns
          sns_configs:
            - topic_arn: ${aws_sns_topic.alerts.arn}
              sigv4:
                region: ${data.aws_region.current.region}
              send_resolved: true
  EOT
}

data "aws_region" "current" {}

output "remote_write_url" { value = "${aws_prometheus_workspace.this.prometheus_endpoint}api/v1/remote_write" }
output "alerts_topic_arn" { value = aws_sns_topic.alerts.arn }
