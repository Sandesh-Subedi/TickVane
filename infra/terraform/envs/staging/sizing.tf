# Staging: same topology as prod, smaller and cheaper (single NAT, no DB HA replica).
locals {
  sizing = {
    single_nat_gateway  = true
    node_instance_types = ["m7g.large"]
    node_min            = 2
    node_max            = 6
    msk_instance_type   = "kafka.t3.small"
    msk_volume_gb       = 100
    db_milli_cpu        = 1000
    db_memory_gb        = 4
    db_ha_replicas      = 0
    cognito_tier        = "ESSENTIALS"
  }
}
