variable "aws_region" {
  type        = string
  description = "AWS region."
  default     = "us-east-1"
}

variable "site_name" {
  type        = string
  description = "Website name (lowercase letters, digits, dashes)."
  validation {
    condition     = can(regex("^[a-z0-9][a-z0-9-]{0,39}$", var.site_name))
    error_message = "site_name must match ^[a-z0-9][a-z0-9-]{0,39}$"
  }
}

variable "s3_bucket" {
  type        = string
  description = "Existing S3 bucket that holds the uploaded website ZIP."
}

variable "zip_key" {
  type        = string
  description = "S3 object key of the normalised website ZIP."
}

variable "instance_type" {
  type        = string
  description = "EC2 instance type for the Windows web server."
  default     = "t3.micro"
}

variable "key_name" {
  type        = string
  description = "Optional EC2 key pair (only needed for RDP/password retrieval). Empty = none."
  default     = ""
}

variable "allowed_rdp_cidr" {
  type        = string
  description = "CIDR allowed to RDP (3389), e.g. 203.0.113.4/32. Empty = RDP closed."
  default     = ""
}

variable "vpc_cidr_block" {
  type    = string
  default = "10.0.0.0/16"
}

variable "public_subnet_cidr" {
  type    = string
  default = "10.0.0.0/24"
}
