variable "common_tags" {
  type = map(string)
}
variable "naming_prefix" {
  type = string
}
variable "instance_type" {
  type = string
}
variable "key_name" {
  type = string
}
variable "subnet_id" {
  type = string
}
variable "security_group_ids" {
  type = list(string)
}
variable "site_name" {
  type = string
}
variable "s3_bucket" {
  type = string
}
variable "zip_key" {
  type = string
}
variable "aws_region" {
  type = string
}
