# Production: NAT per AZ, HA database replica, Cognito threat protection.
locals {
  sizing = {
    single_nat_gateway  = false
    node_instance_types = ["m7g.xlarge"]
    node_min            = 3
    node_max            = 50
    msk_instance_type   = "kafka.m7g.large"
    msk_volume_gb       = 500
    db_milli_cpu        = 4000
    db_memory_gb        = 16
    db_ha_replicas      = 1
    cognito_tier        = "PLUS"
  }
}
