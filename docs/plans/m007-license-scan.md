# M7 Phase A NuGet License Scan

> Scanned from `src/Hemou.ParseWorker/obj/project.assets.json` and `tests/Hemou.Infrastructure.Tests/obj/project.assets.json` after `dotnet restore`.
> Policy: Permissive OSS licenses only (`MIT`, `Apache-2.0`, `BSD`, `MS-PL`). Zero copyleft (including MPL), AGPL, GPL, or commercial dependencies.

## New Direct & Transitive Packages (`Hemou.ParseWorker`)

| Package | Version | Direct / Transitive | License | Status |
| :--- | :--- | :--- | :--- | :--- |
| `AngleSharp` | `1.11.1` | Direct | `MIT` | Approved |
| `CsvHelper` | `33.1.0` | Direct | `MS-PL OR Apache-2.0` | Approved |
| `DocumentFormat.OpenXml` | `3.5.1` | Direct | `MIT` | Approved |
| `DocumentFormat.OpenXml.Framework` | `3.5.1` | Transitive (`DocumentFormat.OpenXml`) | `MIT` | Approved |
| `System.IO.Packaging` | `10.0.2` | Transitive (`DocumentFormat.OpenXml.Framework`) | `MIT` | Approved |
| `MimeKit` | `5.0.0` | Direct | `MIT` | Approved |
| `MimeKit.Core` | `5.0.0` | Transitive (`MimeKit`) | `MIT` | Approved |
| `MimeKit.Cryptography` | `5.0.0` | Transitive (`MimeKit`) | `MIT` | Approved |
| `BouncyCastle.Cryptography` | `2.7.0` | Transitive (`MimeKit.Cryptography`) | `MIT` | Approved |
| `System.Security.Cryptography.Pkcs` | `10.0.13` | Transitive (`MimeKit.Cryptography`) | `MIT` | Approved |
| `YamlDotNet` | `18.1.0` | Direct | `MIT` | Approved |

## New Direct Packages (`Hemou.Infrastructure.Tests` — Test Fixtures Only)

| Package | Version | Direct / Transitive | License | Status |
| :--- | :--- | :--- | :--- | :--- |
| `DocumentFormat.OpenXml` | `3.5.1` | Direct | `MIT` | Approved |
| `MimeKit` | `5.0.0` | Direct | `MIT` | Approved |

## Security Audit

- `dotnet restore` with `TreatWarningsAsErrors=true` and NuGet vulnerability auditing (`NU1901`–`NU1904`) passed with **0 advisories** across all 16 projects in `Hemou.slnx`.
