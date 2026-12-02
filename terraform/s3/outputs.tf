output "bucket_name" {
  description = "Olusturulan GameGaraj S3 bucket adi"
  value       = aws_s3_bucket.gamegaraj.id
}

output "bucket_arn" {
  description = "Olusturulan GameGaraj S3 bucket ARN"
  value       = aws_s3_bucket.gamegaraj.arn
}

output "folders" {
  description = "Olusturulan ana klasorler"
  value       = [for f in var.folders : "s3://${aws_s3_bucket.gamegaraj.id}/${trim(f, "/")}/"]
}
