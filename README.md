# One-Click Website Deployment System

**Using Terraform, VB.NET and ASP.NET Core** — upload a static website ZIP (HTML/CSS/JS), click **Deploy Website**, get a live URL.

```
Browser (Bootstrap UI)
   │  REST (cookie auth)
   ▼
ASP.NET Core 8 (C#)  ── SQLite (users, deployments, logs)   src/OneClickDeploy.Web
   │  background job
   ▼
Deployment Manager (VB.NET class library)                    src/OneClickDeploy.Core
   ├─ ZipValidator   : validate + safe extract (zip-slip / ZIP-bomb / file-type checks)
   ├─ Simulate       : publish into a folder served by the dashboard (demo, no IIS/AWS)
   ├─ LocalIis       : scripts/Deploy-Website.ps1  → IIS site, versioned releases, health check, rollback
   └─ Aws            : S3 upload → Terraform (VPC + IAM + Windows EC2) → EC2 user-data installs IIS and publishes the ZIP
```

## Modules (from the brief)

| # | Module | Where |
|---|--------|-------|
| 1 | User login (register / login / logout) | `Program.cs`, `PasswordHasher.cs` (PBKDF2), cookie auth |
| 2 | Website upload | `POST /api/deployments`, `wwwroot` |
| 3 | Deployment configuration (hosting target, EC2 size) | upload form + `appsettings.json` |
| 4 | Infrastructure provisioning (Terraform) | `terraform/`, `DeploymentManager.DeployAws` |
| 5 | IIS configuration (PowerShell) | `scripts/Deploy-Website.ps1`, `scripts/Setup-Iis.ps1`, EC2 user-data |
| 6 | Website deployment | `DeploymentManager` |
| 7 | Deployment monitoring (status + live logs) | dashboard table + log viewer |

## Quick start (works on any machine — Simulate mode)

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet run --project src/OneClickDeploy.Web --urls http://localhost:5080
```

Open http://localhost:5080 → **Register** → choose a ZIP containing `index.html` (or one top-level folder containing it) → **Deploy Website**.
The dashboard shows Website Name, Status, Web Server, Hosting Platform, Method and the **live URL** (`/sites/<name>/`).

## Local IIS mode (real IIS on your Windows PC)

1. Elevated PowerShell: `.\scripts\Setup-Iis.ps1` (enables IIS once).
2. In `src/OneClickDeploy.Web/appsettings.json` set `"AllowedModes": [ "Simulate", "LocalIis" ]`.
3. Start the dashboard **as Administrator**. Pick *Local Windows IIS* when deploying.
   Each site gets its own app pool + port (from `IisBasePort`, default 8081 upward), numbered release folders
   under `C:\inetpub\oneclick-sites\<name>\r_N`, a health check, automatic rollback on failure, and old-release pruning.

## AWS EC2 mode (Terraform)

Prerequisites: AWS CLI configured (`aws configure`), Terraform ≥ 1.3, and an **existing S3 bucket** for the ZIPs.

```jsonc
// appsettings.json  →  "Deployment"
"AllowedModes": [ "Simulate", "Aws" ],
"S3Bucket": "my-oneclick-uploads",
"AwsRegion": "us-east-1",
"KeyPairName": ""            // optional, only for RDP
```

Flow: ZIP is validated and re-packaged → uploaded to S3 → a per-site copy of `terraform/` is applied
(VPC, public subnet, security group with **HTTP open and RDP closed**, least-privilege IAM role that can read only that ZIP,
IMDSv2, encrypted disk, Windows Server 2022 `t3.micro`) → user-data installs IIS, downloads the ZIP and publishes it →
the dashboard polls the public IP and shows the URL. **Remove** in the dashboard runs `terraform destroy`.

> ⚠️ AWS resources cost money (a `t3.micro` Windows instance is not free-tier eligible in all accounts). Use **Remove** when done.
> AWS mode was written to the Terraform/AWS docs but **not executed** during development (no AWS credentials/Terraform here) —
> run `terraform validate` in `terraform/` and test with a throw-away account first.

## Security notes

* Only static file types are accepted (no `.exe`, `.php`, `.aspx`, `.ps1`, `web.config`, …); ZIPs are checked for path traversal, size and file-count limits.
* Hosted sites are served with `Content-Security-Policy: sandbox`, so uploaded JavaScript cannot read the dashboard's session.
* Passwords: PBKDF2-SHA256 (120k iterations). Auth cookie is `HttpOnly` + `SameSite=Strict`.
* Site names are sanitised; a name can't be taken over by another user.
* Add HTTPS (reverse proxy / `--urls https://...`) before exposing the dashboard beyond localhost.

## Tests

```powershell
dotnet test                       # 25 unit tests (ZIP validation, site names, Simulate deploy/redeploy/remove)
.\scripts\Smoke-Test.ps1 -BaseUrl http://localhost:5080   # end-to-end against a running dashboard
```

## Repository layout

```
src/OneClickDeploy.Core   VB.NET deployment engine
src/OneClickDeploy.Web    ASP.NET Core (C#) API + Bootstrap UI
terraform/                VPC + IAM + Windows EC2 (IIS) modules
scripts/                  Deploy-Website.ps1, Setup-Iis.ps1, Smoke-Test.ps1
tests/                    xUnit tests
```

## Credits & licences

See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) — Terraform VPC/EC2 layout adapted from
`chinmayto/terraform-aws-windows-webserver` (no licence file published), release-folder pattern from `wallymathieu/iis-deploy` (MIT),
ideas from `veera-bharath/iis-deploy-cli` (MIT per its README).
