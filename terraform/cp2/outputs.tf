output "instance_id" {
  description = "Olusturulan EC2 instance ID"
  value       = module.node.instance_id
}

output "public_ip" {
  description = "EC2 Public IP (SSH icin)"
  value       = module.node.public_ip
}
