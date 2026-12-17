# Amazon MSK (provisioned, 3 brokers across 3 AZs) with TLS in transit, KMS at rest and SASL/SCRAM auth.
# Topic-level defaults enforce durability: RF=3, min.insync.replicas=2, no auto-created topics.

variable "name" { type = string }
variable "kafka_version" {
  type    = string
  default = "3.9.x"
}
variable "broker_instance_type" {
  type    = string
  default = "kafka.m7g.large"
}
variable "broker_volume_gb" {
  type    = number
  default = 500
}
variable "vpc_id" { type = string }
variable "subnet_ids" { type = list(string) }
variable "client_security_group_ids" {
  type        = list(string)
  description = "Security groups (EKS nodes) allowed to reach the brokers."
}
variable "tags" {
  type    = map(string)
  default = {}
}

resource "aws_kms_key" "msk" {
  description         = "${var.name} MSK encryption"
  enable_key_rotation = true
  tags                = var.tags
}

resource "aws_security_group" "msk" {
  name_prefix = "${var.name}-msk-"
  vpc_id      = var.vpc_id
  tags        = var.tags

  lifecycle {
    create_before_destroy = true
  }
}

resource "aws_vpc_security_group_ingress_rule" "scram" {
  for_each                     = toset(var.client_security_group_ids)
  security_group_id            = aws_security_group.msk.id
  referenced_security_group_id = each.value
  ip_protocol                  = "tcp"
  from_port                    = 9096
  to_port                      = 9096
  description                  = "SASL/SCRAM over TLS from cluster nodes"
}

resource "aws_msk_configuration" "this" {
  name           = "${var.name}-config"
  kafka_versions = [var.kafka_version]

  server_properties = <<-PROPS
    auto.create.topics.enable      = false
    default.replication.factor     = 3
    min.insync.replicas            = 2
    num.partitions                 = 12
    unclean.leader.election.enable = false
    log.retention.hours            = 168
  PROPS
}

resource "aws_cloudwatch_log_group" "msk" {
  name              = "/aws/msk/${var.name}"
  retention_in_days = 30
  tags              = var.tags
}

resource "aws_msk_cluster" "this" {
  cluster_name           = var.name
  kafka_version          = var.kafka_version
  number_of_broker_nodes = 3

  broker_node_group_info {
    instance_type   = var.broker_instance_type
    client_subnets  = var.subnet_ids
    security_groups = [aws_security_group.msk.id]
    storage_info {
      ebs_storage_info {
        volume_size = var.broker_volume_gb
      }
    }
  }

  configuration_info {
    arn      = aws_msk_configuration.this.arn
    revision = aws_msk_configuration.this.latest_revision
  }

  client_authentication {
    sasl {
      scram = true
    }
  }

  encryption_info {
    encryption_at_rest_kms_key_arn = aws_kms_key.msk.arn
    encryption_in_transit {
      client_broker = "TLS"
      in_cluster    = true
    }
  }

  enhanced_monitoring = "PER_TOPIC_PER_PARTITION" # consumer lag per partition in CloudWatch

  logging_info {
    broker_logs {
      cloudwatch_logs {
        enabled   = true
        log_group = aws_cloudwatch_log_group.msk.name
      }
    }
  }

  tags = var.tags
}

# SCRAM credentials: MSK requires secrets named "AmazonMSK_*" encrypted with a customer-managed key.
resource "random_password" "scram" {
  length  = 40
  special = false
}

resource "aws_secretsmanager_secret" "scram" {
  name       = "AmazonMSK_${var.name}_app"
  kms_key_id = aws_kms_key.msk.arn
  tags       = var.tags
}

resource "aws_secretsmanager_secret_version" "scram" {
  secret_id     = aws_secretsmanager_secret.scram.id
  secret_string = jsonencode({ username = "marketintel", password = random_password.scram.result })
}

resource "aws_msk_scram_secret_association" "this" {
  cluster_arn     = aws_msk_cluster.this.arn
  secret_arn_list = [aws_secretsmanager_secret.scram.arn]
  depends_on      = [aws_secretsmanager_secret_version.scram]
}

variable "alerts_topic_arn" {
  type    = string
  default = ""
}

# Consumer lag on the aggregator group: the earliest signal that candles are falling behind.
resource "aws_cloudwatch_metric_alarm" "aggregation_lag" {
  count               = var.alerts_topic_arn == "" ? 0 : 1
  alarm_name          = "${var.name}-aggregation-consumer-lag"
  alarm_description   = "Aggregator is behind on md.trades.v1. Runbook: docs/runbooks/consumer-lag.md"
  namespace           = "AWS/Kafka"
  metric_name         = "MaxOffsetLag"
  statistic           = "Maximum"
  period              = 60
  evaluation_periods  = 5
  threshold           = 50000
  comparison_operator = "GreaterThanThreshold"
  treat_missing_data  = "notBreaching"
  dimensions          = {
    "Cluster Name"   = aws_msk_cluster.this.cluster_name
    "Consumer Group" = "aggregation-1m"
    "Topic" = "md.trades.v1"
  }
  alarm_actions = [var.alerts_topic_arn]
  ok_actions    = [var.alerts_topic_arn]
  tags          = var.tags
}

output "bootstrap_brokers_sasl_scram" { value = aws_msk_cluster.this.bootstrap_brokers_sasl_scram }
output "scram_secret_arn" { value = aws_secretsmanager_secret.scram.arn }
output "kms_key_arn" { value = aws_kms_key.msk.arn }
