terraform {
  required_version = ">= 1.5.0"

  required_providers {
    aws = {
      source  = "hashicorp/aws"
      version = "~> 5.0"
    }
  }
}

provider "aws" {
  region = var.aws_region
}

# ==============================================================================
# 1. SNS Topic & Email Subscription
# ==============================================================================
resource "aws_sns_topic" "ec2_alerts" {
  name = "gamegaraj-ec2-alerts"
}

resource "aws_sns_topic_subscription" "email" {
  topic_arn = aws_sns_topic.ec2_alerts.arn
  protocol  = "email"
  endpoint  = var.alert_email
}

# ==============================================================================
# 2. CloudWatch Alarms (CPU >= 90% ve RAM >= 90%)
# ==============================================================================
resource "aws_cloudwatch_metric_alarm" "cpu_high" {
  for_each = var.instances

  alarm_name          = "${each.key}-cpu-high-${var.cpu_threshold}pct"
  alarm_description   = "${each.key} (${each.value}) CPU kullanimi %${var.cpu_threshold} uzerine cikti."
  comparison_operator = "GreaterThanOrEqualToThreshold"
  evaluation_periods  = var.evaluation_periods
  metric_name         = "CPUUtilization"
  namespace           = "AWS/EC2"
  period              = var.evaluation_period_seconds
  statistic           = "Average"
  threshold           = var.cpu_threshold
  treat_missing_data  = "notBreaching"

  dimensions = {
    InstanceId = each.value
  }

  alarm_actions = [aws_sns_topic.ec2_alerts.arn]
  ok_actions    = [aws_sns_topic.ec2_alerts.arn]
}

resource "aws_cloudwatch_metric_alarm" "ram_high" {
  for_each = var.instances

  alarm_name          = "${each.key}-ram-high-${var.ram_threshold}pct"
  alarm_description   = "${each.key} (${each.value}) RAM kullanimi %${var.ram_threshold} uzerine cikti."
  comparison_operator = "GreaterThanOrEqualToThreshold"
  evaluation_periods  = var.evaluation_periods
  metric_name         = "mem_used_percent"
  namespace           = "CWAgent"
  period              = var.evaluation_period_seconds
  statistic           = "Average"
  threshold           = var.ram_threshold
  treat_missing_data  = "notBreaching"

  dimensions = {
    InstanceId = each.value
  }

  alarm_actions = [aws_sns_topic.ec2_alerts.arn]
  ok_actions    = [aws_sns_topic.ec2_alerts.arn]
}

# ==============================================================================
# 3. CloudWatch Dashboard (6 Makine: Isim + CPU + RAM + Alarm Durumu)
# ==============================================================================
locals {
  instance_names = sort(keys(var.instances))

  all_alarm_arns = concat(
    [for a in aws_cloudwatch_metric_alarm.cpu_high : a.arn],
    [for a in aws_cloudwatch_metric_alarm.ram_high : a.arn]
  )

  per_instance_widgets = flatten([
    for idx, name in local.instance_names : [
      {
        type   = "metric"
        x      = 0
        y      = 4 + idx * 6
        width  = 12
        height = 6
        properties = {
          title   = "${name} (${var.instances[name]}) - CPU (%)"
          view    = "timeSeries"
          stacked = false
          region  = var.aws_region
          stat    = "Average"
          period  = 60
          yAxis = {
            left = {
              min = 0
              max = 100
            }
          }
          annotations = {
            horizontal = [
              {
                label = "Alarm Esigi (%${var.cpu_threshold})"
                value = var.cpu_threshold
                color = "#d62728"
              }
            ]
          }
          metrics = [
            ["AWS/EC2", "CPUUtilization", "InstanceId", var.instances[name], { label = "${name} CPU", stat = "Average", period = 60 }]
          ]
        }
      },
      {
        type   = "metric"
        x      = 12
        y      = 4 + idx * 6
        width  = 12
        height = 6
        properties = {
          title   = "${name} (${var.instances[name]}) - RAM (%)"
          view    = "timeSeries"
          stacked = false
          region  = var.aws_region
          stat    = "Average"
          period  = 60
          yAxis = {
            left = {
              min = 0
              max = 100
            }
          }
          annotations = {
            horizontal = [
              {
                label = "Alarm Esigi (%${var.ram_threshold})"
                value = var.ram_threshold
                color = "#d62728"
              }
            ]
          }
          metrics = [
            ["CWAgent", "mem_used_percent", "InstanceId", var.instances[name], { label = "${name} RAM", stat = "Average", period = 60 }]
          ]
        }
      }
    ]
  ])
}

resource "aws_cloudwatch_dashboard" "main" {
  dashboard_name = var.dashboard_name

  dashboard_body = jsonencode({
    widgets = concat(
      [
        {
          type   = "alarm"
          x      = 0
          y      = 0
          width  = 24
          height = 4
          properties = {
            title  = "Alarm Durumlari (CPU & RAM >= %${var.cpu_threshold})"
            alarms = local.all_alarm_arns
          }
        }
      ],
      local.per_instance_widgets
    )
  })
}
