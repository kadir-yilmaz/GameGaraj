variable "aws_region" {
  description = "AWS bolgesi"
  type        = string
  default     = "eu-north-1"
}

variable "bucket_prefix" {
  description = "Bucket adi on eki (sonuna AWS Account ID eklenir)"
  type        = string
  default     = "gamegaraj-storage"
}

variable "bucket_name" {
  description = "Opsiyonel sabit bucket adi (bos birakilirsa <bucket_prefix>-<account_id> kullanilir)"
  type        = string
  default     = ""
}

variable "folders" {
  description = "Bucket icinde olusturulacak ana klasorler"
  type        = list(string)
  default = [
    "photos",
    "images",
    "invoices",
    "db-backups",
  ]
}
