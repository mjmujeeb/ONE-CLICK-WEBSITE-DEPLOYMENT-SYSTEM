# Third-party notices

This project was built on, and takes ideas from, existing open-source work. All code in this repository was written
for this project; the sources below informed its structure.

## chinmayto/terraform-aws-windows-webserver
https://github.com/chinmayto/terraform-aws-windows-webserver — the VPC / public subnet / internet gateway / route table /
security-group layout and the "EC2 Windows + user-data installs IIS" idea behind `terraform/modules/vpc` and `terraform/modules/web`.

**Licence status: the repository contains no LICENSE file** (checked at clone time), so no licence is granted for copying its code.
The Terraform here is a rewrite (different provider version, AMI, IAM role, S3-based deployment, restricted RDP, IMDSv2, per-site
state) that follows the same general, widely-documented AWS pattern. If you need certainty for submission, ask the author
for a licence or replace the VPC module with the official `terraform-aws-modules/vpc` (Apache-2.0).

## wallymathieu/iis-deploy  (MIT)
https://github.com/wallymathieu/iis-deploy — the pattern of deploying into a new numbered release folder (`r_N`),
switching the IIS site's physical path, and pruning old releases (`scripts/Deploy-Website.ps1`).

```
MIT License

Copyright (c) 2025 Oskar Mathieu Gewalli

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## veera-bharath/iis-deploy-cli  (MIT per its README) and veera-bharath/AutoDeploy
Reviewed for ideas: backup/auto-rollback after a failed deploy, health-check with retries, history log. No code copied.

## NuGet / CDN dependencies
Microsoft.Data.Sqlite (MIT), Bootstrap 5.3 via jsDelivr CDN (MIT), xUnit (Apache-2.0).
