variable "aws_region" {
  description = "AWS bolgesi"
  type        = string
  default     = "eu-north-1"
}

variable "dashboard_name" {
  description = "CloudWatch dashboard adi"
  type        = string
  default     = "GameGaraj-EC2-Overview"
}

variable "alert_email" {
  description = "Alarm bildirimlerinin gonderilecegi e-posta adresi"
  type        = string
}

variable "instances" {
  description = "Izlenecek EC2 makineleri (Gorunen Ad => Instance ID)"
  type        = map(string)
  default = {
    "aws-cp1"   = "i-06f9e570da229bcf4"
    "aws-cp2"   = "i-0f3ec986df0a1d399"
    "aws-wk1"   = "i-030c8b8296e7c8bf9"
    "aws-wk2"   = "i-056ec7e105879d911"
    "aws-infra" = "i-0c9bd68b1537fd7c4"
    "aws-node6" = "i-0621d26a4cac307df"
  }
}

variable "cpu_threshold" {
  description = "CPU alarm esik degeri (%)"
  type        = number
  default     = 90
}

variable "ram_threshold" {
  description = "RAM alarm esik degeri (%)"
  type        = number
  default     = 90
}

variable "evaluation_period_seconds" {
  description = "Metrik degerlendirme periyodu (saniye)"
  type        = number
  default     = 60
}

variable "evaluation_periods" {
  description = "Alarm tetiklenmesi icin art arda esigi asmasi gereken periyot sayisi"
  type        = number
  default     = 3
}

variable "create_cwagent_iam_profile" {
  description = "EC2'lerin RAM metrigini CloudWatch'a basabilmesi icin IAM Instance Profile olustur"
  type        = bool
  default     = true
}
