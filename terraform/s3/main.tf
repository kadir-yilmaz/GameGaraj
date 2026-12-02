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

locals {
  bucket_name = var.bucket_name != "" ? var.bucket_name : "${var.bucket_prefix}-${data.aws_caller_identity.current.account_id}"
}

resource "aws_s3_bucket" "gamegaraj" {
  bucket = local.bucket_name

  tags = {
    Project     = "GameGaraj"
    ManagedBy   = "Terraform"
    Environment = "production"
  }
}

resource "aws_s3_bucket_ownership_controls" "gamegaraj" {
  bucket = aws_s3_bucket.gamegaraj.id

  rule {
    object_ownership = "BucketOwnerEnforced"
  }
}

resource "aws_s3_bucket_public_access_block" "gamegaraj" {
  bucket = aws_s3_bucket.gamegaraj.id

  block_public_acls       = true
  block_public_policy     = true
  ignore_public_acls      = true
  restrict_public_buckets = true
}

resource "aws_s3_bucket_server_side_encryption_configuration" "gamegaraj" {
  bucket = aws_s3_bucket.gamegaraj.id

  rule {
    apply_server_side_encryption_by_default {
      sse_algorithm = "AES256"
    }
  }
}

resource "aws_s3_bucket_versioning" "gamegaraj" {
  bucket = aws_s3_bucket.gamegaraj.id

  versioning_configuration {
    status = "Enabled"
  }
}

resource "aws_s3_bucket_lifecycle_configuration" "gamegaraj" {
  bucket = aws_s3_bucket.gamegaraj.id

  rule {
    id     = "cleanup-noncurrent-and-multipart"
    status = "Enabled"

    filter {}

    abort_incomplete_multipart_upload {
      days_after_initiation = 7
    }

    noncurrent_version_expiration {
      noncurrent_days = 30
    }
  }
}

# Standart klasor yapisi (S3 Console'da duzenli gorunum icin)
resource "aws_s3_object" "folders" {
  for_each = toset(var.folders)

  bucket       = aws_s3_bucket.gamegaraj.id
  key          = "${trim(each.value, "/")}/"
  content_type = "application/x-directory"
}
