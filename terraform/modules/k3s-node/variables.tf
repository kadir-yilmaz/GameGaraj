variable "node_name" {
  description = "EC2 ve sunucu hostname adi"
  type        = string
}

variable "role" {
  description = "Node Role etiketi (orn: k3s-control-plane, k3s-worker, k3s-infra)"
  type        = string
}

variable "instance_type" {
  description = "EC2 instance tipi"
  type        = string
}

variable "disk_size_gb" {
  description = "Root disk boyutu (GB)"
  type        = number
  default     = 15
}

variable "key_name" {
  description = "AWS EC2 SSH key pair adi"
  type        = string
}

variable "allowed_ssh_cidr" {
  description = "SSH erisimi verilecek IP blogu"
  type        = string
  default     = "0.0.0.0/0"
}

variable "sg_description" {
  description = "Security group aciklamasi"
  type        = string
  default     = "SSH access and outbound traffic for Tailscale + K3s"
}

variable "extra_packages" {
  description = "cloud-init sirasinda kurulacak ek paketler"
  type        = string
  default     = "curl htop"
}
