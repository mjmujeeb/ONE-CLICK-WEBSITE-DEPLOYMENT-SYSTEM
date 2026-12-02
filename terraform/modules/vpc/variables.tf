variable "aws_region" {
  type = string
}
variable "vpc_cidr_block" {
  type = string
}
variable "public_subnet_cidr" {
  type = string
}
variable "enable_dns_hostnames" {
  type = bool
}
variable "allowed_rdp_cidr" {
  type = string
}
variable "common_tags" {
  type = map(string)
}
variable "naming_prefix" {
  type = string
}
