output "sns_topic_arn" {
  description = "Olusturulan SNS Topic ARN"
  value       = aws_sns_topic.ec2_alerts.arn
}

output "dashboard_url" {
  description = "CloudWatch Dashboard linki"
  value       = "https://${var.aws_region}.console.aws.amazon.com/cloudwatch/home?region=${var.aws_region}#dashboards:name=${aws_cloudwatch_dashboard.main.dashboard_name}"
}

output "cwagent_instance_profile_name" {
  description = "EC2'lere atanacak IAM Instance Profile adi (RAM metrigi icin)"
  value       = var.create_cwagent_iam_profile ? aws_iam_instance_profile.cwagent[0].name : null
}
