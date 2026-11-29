# ==============================================================================
# EC2'lerin CloudWatch'a RAM (mem_used_percent) metrigi gonderebilmesi icin
# IAM Role ve Instance Profile. (Olusturulduktan sonra EC2 Console -> Actions ->
# Security -> Modify IAM role ile 6 makineye atanmalidir.)
# ==============================================================================
resource "aws_iam_role" "cwagent" {
  count = var.create_cwagent_iam_profile ? 1 : 0
  name  = "gamegaraj-ec2-cwagent-role"

  assume_role_policy = jsonencode({
    Version = "2012-10-17"
    Statement = [
      {
        Effect = "Allow"
        Principal = {
          Service = "ec2.amazonaws.com"
        }
        Action = "sts:AssumeRole"
      }
    ]
  })
}

resource "aws_iam_role_policy_attachment" "cwagent" {
  count      = var.create_cwagent_iam_profile ? 1 : 0
  role       = aws_iam_role.cwagent[0].name
  policy_arn = "arn:aws:iam::aws:policy/CloudWatchAgentServerPolicy"
}

resource "aws_iam_instance_profile" "cwagent" {
  count = var.create_cwagent_iam_profile ? 1 : 0
  name  = "gamegaraj-ec2-cwagent-profile"
  role  = aws_iam_role.cwagent[0].name
}
