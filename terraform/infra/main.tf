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

module "node" {
  source = "../modules/k3s-node"

  node_name        = var.node_name
  role             = "k3s-infra"
  instance_type    = var.instance_type
  disk_size_gb     = var.disk_size_gb
  key_name         = var.key_name
  allowed_ssh_cidr = var.allowed_ssh_cidr
  sg_description   = "SSH access and outbound traffic for Tailscale + K3s infra node"
  extra_packages   = "curl htop"
}
