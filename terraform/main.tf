terraform {
  required_version = ">= 1.3"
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

locals {
  naming_prefix = "oneclick-${var.site_name}"
  common_tags = {
    project   = "one-click-website-deployment"
    site      = var.site_name
    managedBy = "terraform"
  }
}

module "vpc" {
  source               = "./modules/vpc"
  aws_region           = var.aws_region
  vpc_cidr_block       = var.vpc_cidr_block
  public_subnet_cidr   = var.public_subnet_cidr
  enable_dns_hostnames = true
  allowed_rdp_cidr     = var.allowed_rdp_cidr
  common_tags          = local.common_tags
  naming_prefix        = local.naming_prefix
}

module "web" {
  source             = "./modules/web"
  instance_type      = var.instance_type
  key_name           = var.key_name
  subnet_id          = module.vpc.subnet_id
  security_group_ids = module.vpc.security_group_ids
  site_name          = var.site_name
  s3_bucket          = var.s3_bucket
  zip_key            = var.zip_key
  aws_region         = var.aws_region
  common_tags        = local.common_tags
  naming_prefix      = local.naming_prefix
}
