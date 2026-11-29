output "instance_id" {
  description = "aws-db EC2 Instance ID"
  value       = aws_instance.db.id
}

output "public_ip" {
  description = "aws-db Public IP"
  value       = aws_instance.db.public_ip
}

output "backup_s3_uri" {
  description = "S3 DB backup klasor yolu"
  value       = "s3://${data.aws_s3_bucket.backups.id}/${var.backup_s3_prefix}"
}
