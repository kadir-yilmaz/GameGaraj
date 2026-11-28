output "instance_id" {
  description = "Olusturulan EC2 instance ID"
  value       = aws_instance.this.id
}

output "public_ip" {
  description = "EC2 Public IP (SSH icin)"
  value       = aws_instance.this.public_ip
}

output "security_group_id" {
  description = "Olusturulan Security Group ID"
  value       = aws_security_group.this.id
}
