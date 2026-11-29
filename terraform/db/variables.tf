variable "aws_region" {
  description = "AWS bolgesi"
  type        = string
  default     = "eu-north-1"
}

variable "node_name" {
  description = "EC2 makine adi"
  type        = string
  default     = "aws-db"
}

variable "instance_type" {
  description = "EC2 instance tipi (aws-wk2 ile ayni: m7i-flex.large)"
  type        = string
  default     = "m7i-flex.large"
}

variable "disk_size_gb" {
  description = "Root disk boyutu (GB)"
  type        = number
  default     = 40
}

variable "key_name" {
  description = "AWS EC2 SSH key pair adi"
  type        = string
  default     = "my pair name1"
}

variable "allowed_ssh_cidr" {
  description = "SSH erisimi verilecek IP blogu"
  type        = string
  default     = "0.0.0.0/0"
}

variable "backup_bucket_name" {
  description = "Mevcut S3 backup bucket adi (Udemy S3 bucket)"
  type        = string
  default     = "udemy-eks-photos-a8726997"
}

variable "backup_s3_prefix" {
  description = "S3 bucket icindeki GameGaraj DB backup klasoru"
  type        = string
  default     = "gamegaraj-db-backups"
}
