# En guncel Ubuntu 24.04 LTS (amd64, gp3) imajini otomatik secer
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

# K3s trafigi Tailscale uzerinden aktigi icin disariya sadece SSH acilir
resource "aws_security_group" "this" {
  name        = "${var.node_name}-sg"
  description = var.sg_description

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

resource "aws_instance" "this" {
  ami                    = data.aws_ami.ubuntu.id
  instance_type          = var.instance_type
  key_name               = var.key_name
  vpc_security_group_ids = [aws_security_group.this.id]

  root_block_device {
    volume_size = var.disk_size_gb
    volume_type = "gp3"
  }

  user_data = templatefile("${path.module}/cloud-init.sh.tftpl", {
    node_name      = var.node_name
    extra_packages = var.extra_packages
  })

  tags = {
    Name = var.node_name
    Role = var.role
  }

  lifecycle {
    ignore_changes = [ami, user_data]
  }
}
