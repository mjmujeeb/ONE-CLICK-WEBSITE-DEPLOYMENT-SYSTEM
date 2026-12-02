data "aws_ami" "windows" {
  most_recent = true
  owners      = ["amazon"]
  filter {
    name   = "name"
    values = ["Windows_Server-2022-English-Full-Base*"]
  }
}

# The instance may only read the one ZIP it needs.
resource "aws_iam_role" "web" {
  name_prefix = "${var.naming_prefix}-"
  assume_role_policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Effect    = "Allow"
      Action    = "sts:AssumeRole"
      Principal = { Service = "ec2.amazonaws.com" }
    }]
  })
  tags = var.common_tags
}

resource "aws_iam_role_policy" "read_zip" {
  name = "read-site-zip"
  role = aws_iam_role.web.id
  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Effect   = "Allow"
      Action   = ["s3:GetObject"]
      Resource = "arn:aws:s3:::${var.s3_bucket}/${var.zip_key}"
    }]
  })
}

resource "aws_iam_instance_profile" "web" {
  name_prefix = "${var.naming_prefix}-"
  role        = aws_iam_role.web.name
}

resource "aws_instance" "web" {
  ami                    = data.aws_ami.windows.id
  instance_type          = var.instance_type
  key_name               = var.key_name == "" ? null : var.key_name
  subnet_id              = var.subnet_id
  vpc_security_group_ids = var.security_group_ids
  iam_instance_profile   = aws_iam_instance_profile.web.name

  user_data = templatefile("${path.module}/userdata.ps1.tpl", {
    site_name = var.site_name
    bucket    = var.s3_bucket
    zip_key   = var.zip_key
    region    = var.aws_region
  })
  user_data_replace_on_change = true

  metadata_options {
    http_tokens = "required" # IMDSv2 only
  }

  root_block_device {
    volume_size = 30
    encrypted   = true
  }

  tags = merge(var.common_tags, { Name = "${var.naming_prefix}-ec2" })
}
