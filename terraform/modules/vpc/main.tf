# VPC layout (VPC, IGW, public subnet, route table, security group) adapted from the structure of
# chinmayto/terraform-aws-windows-webserver. Changes: RDP is closed by default (was open to the world),
# CIDRs/names are parameterised, security group IDs are exported for use with vpc_security_group_ids.

data "aws_availability_zones" "available" {
  state = "available"
}

resource "aws_vpc" "app_vpc" {
  cidr_block           = var.vpc_cidr_block
  enable_dns_hostnames = var.enable_dns_hostnames
  tags                 = merge(var.common_tags, { Name = "${var.naming_prefix}-vpc" })
}

resource "aws_internet_gateway" "igw" {
  vpc_id = aws_vpc.app_vpc.id
  tags   = merge(var.common_tags, { Name = "${var.naming_prefix}-igw" })
}

resource "aws_subnet" "public_subnet" {
  vpc_id                  = aws_vpc.app_vpc.id
  cidr_block              = var.public_subnet_cidr
  map_public_ip_on_launch = true
  availability_zone       = data.aws_availability_zones.available.names[0]
  tags                    = merge(var.common_tags, { Name = "${var.naming_prefix}-pubsubnet" })
}

resource "aws_route_table" "public_rt" {
  vpc_id = aws_vpc.app_vpc.id

  route {
    cidr_block = "0.0.0.0/0"
    gateway_id = aws_internet_gateway.igw.id
  }

  tags = merge(var.common_tags, { Name = "${var.naming_prefix}-rtable" })
}

resource "aws_route_table_association" "public_rt_asso" {
  subnet_id      = aws_subnet.public_subnet.id
  route_table_id = aws_route_table.public_rt.id
}

resource "aws_security_group" "sg" {
  name_prefix = "${var.naming_prefix}-"
  description = "HTTP from anywhere; RDP only from allowed_rdp_cidr"
  vpc_id      = aws_vpc.app_vpc.id

  ingress {
    description      = "HTTP"
    from_port        = 80
    to_port          = 80
    protocol         = "tcp"
    cidr_blocks      = ["0.0.0.0/0"]
    ipv6_cidr_blocks = ["::/0"]
  }

  dynamic "ingress" {
    for_each = var.allowed_rdp_cidr == "" ? [] : [var.allowed_rdp_cidr]
    content {
      description = "RDP (restricted)"
      from_port   = 3389
      to_port     = 3389
      protocol    = "tcp"
      cidr_blocks = [ingress.value]
    }
  }

  egress {
    from_port        = 0
    to_port          = 0
    protocol         = "-1"
    cidr_blocks      = ["0.0.0.0/0"]
    ipv6_cidr_blocks = ["::/0"]
  }

  tags = merge(var.common_tags, { Name = "${var.naming_prefix}-sg" })

  lifecycle {
    create_before_destroy = true
  }
}
