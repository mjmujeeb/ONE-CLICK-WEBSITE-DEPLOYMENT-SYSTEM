output "instance_id" {
  value       = module.web.instance_id
  description = "EC2 instance ID."
}

output "website_url" {
  value       = "http://${module.web.public_ip}/"
  description = "Public URL of the deployed website."
}
