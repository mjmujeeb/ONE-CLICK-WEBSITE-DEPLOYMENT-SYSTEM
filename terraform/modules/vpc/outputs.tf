output "subnet_id" {
  value = aws_subnet.public_subnet.id
}

output "security_group_ids" {
  value = [aws_security_group.sg.id]
}
