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

data "aws_caller_identity" "current" {}

data "aws_ami" "ubuntu" {
  most_recent = true
  owners      = ["099720109477"] # Canonical

  filter {
    name   = "name"
    values = ["ubuntu/images/hvm-ssd-gp3/ubuntu-noble-24.04-amd64-server-*"]
  }

  filter {
    name   = "virtualization-type"
    values = ["hvm"]
  }
}

# ==============================================================================
# 1. Mevcut S3 Bucket Referansi (Udemy S3)
# ==============================================================================
data "aws_s3_bucket" "backups" {
  bucket = var.backup_bucket_name
}

# ==============================================================================
# 2. IAM Role (S3 Backup + CloudWatch Agent)
# ==============================================================================
resource "aws_iam_role" "db" {
  name = "${var.node_name}-role"

  assume_role_policy = jsonencode({
    Version = "2012-10-17"
    Statement = [
      {
        Effect    = "Allow"
        Principal = { Service = "ec2.amazonaws.com" }
        Action    = "sts:AssumeRole"
      }
    ]
  })
}

resource "aws_iam_role_policy_attachment" "cwagent" {
  role       = aws_iam_role.db.name
  policy_arn = "arn:aws:iam::aws:policy/CloudWatchAgentServerPolicy"
}

resource "aws_iam_role_policy" "s3_backups" {
  name = "${var.node_name}-s3-backups"
  role = aws_iam_role.db.id

  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [
      {
        Effect = "Allow"
        Action = [
          "s3:ListBucket"
        ]
        Resource = [data.aws_s3_bucket.backups.arn]
      },
      {
        Effect = "Allow"
        Action = [
          "s3:GetObject",
          "s3:PutObject",
          "s3:DeleteObject"
        ]
        Resource = ["${data.aws_s3_bucket.backups.arn}/${var.backup_s3_prefix}/*"]
      }
    ]
  })
}

resource "aws_iam_instance_profile" "db" {
  name = "${var.node_name}-profile"
  role = aws_iam_role.db.name
}

# ==============================================================================
# 3. Security Group & EC2 (aws-db)
# ==============================================================================
resource "aws_security_group" "db" {
  name        = "${var.node_name}-sg"
  description = "SSH and outbound traffic for Tailscale + GameGaraj DBs"

  ingress {
    description = "SSH"
    from_port   = 22
    to_port     = 22
    protocol    = "tcp"
    cidr_blocks = [var.allowed_ssh_cidr]
  }

  egress {
    description = "All outbound"
    from_port   = 0
    to_port     = 0
    protocol    = "-1"
    cidr_blocks = ["0.0.0.0/0"]
  }

  tags = {
    Name = "${var.node_name}-sg"
  }
}

resource "aws_instance" "db" {
  ami                    = data.aws_ami.ubuntu.id
  instance_type          = var.instance_type
  key_name               = var.key_name
  vpc_security_group_ids = [aws_security_group.db.id]
  iam_instance_profile   = aws_iam_instance_profile.db.name

  root_block_device {
    volume_size = var.disk_size_gb
    volume_type = "gp3"
  }

  user_data = templatefile("${path.module}/cloud-init.sh.tftpl", {
    node_name = var.node_name
  })

  tags = {
    Name    = var.node_name
    Role    = "gamegaraj-db"
    Project = "GameGaraj"
  }

  lifecycle {
    ignore_changes = [ami, user_data]
  }
}
