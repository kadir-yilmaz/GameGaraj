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

resource "aws_iam_role_policy" "s3_backups" {
  count = var.create_cwagent_iam_profile ? 1 : 0
  name  = "gamegaraj-ec2-s3-backups"
  role  = aws_iam_role.cwagent[0].id

  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [
      {
        Effect = "Allow"
        Action = ["s3:ListBucket"]
        Resource = [
          "arn:aws:s3:::gamegaraj-storage-654822778084",
          "arn:aws:s3:::udemy-eks-photos-a8726997"
        ]
      },
      {
        Effect = "Allow"
        Action = ["s3:GetObject", "s3:PutObject", "s3:DeleteObject"]
        Resource = [
          "arn:aws:s3:::gamegaraj-storage-654822778084/*",
          # Gecis surecinde eski bucket erisimi korunur
          "arn:aws:s3:::udemy-eks-photos-a8726997/gamegaraj-db-backups/*",
          "arn:aws:s3:::udemy-eks-photos-a8726997/gamegaraj-media/*"
        ]
      }
    ]
  })
}
