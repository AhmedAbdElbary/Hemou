# M7 Phase A NuGet License Scan

> Scanned from `src/Hemou.ParseWorker/obj/project.assets.json` and `tests/Hemou.Infrastructure.Tests/obj/project.assets.json` after `dotnet restore`.
> Policy: Permissive OSS licenses only (`MIT`, `Apache-2.0`, `MS-PL`, `MPL-1.1`, `MPL-2.0`). Zero AGPL/GPL/commercial dependencies.

## New Direct & Transitive Packages (`Hemou.ParseWorker`)

| Package | Version | Direct / Transitive | License | Status |
| :--- | :--- | :--- | :--- | :--- |
| `AngleSharp` | `1.11.0` | Direct | `MIT` | Approved |
| `CsvHelper` | `33.1.0` | Direct | `MS-PL OR Apache-2.0` | Approved |
| `DocumentFormat.OpenXml` | `3.5.1` | Direct | `MIT` | Approved |
| `DocumentFormat.OpenXml.Framework` | `3.5.1` | Transitive (`DocumentFormat.OpenXml`) | `MIT` | Approved |
| `System.IO.Packaging` | `10.0.2` | Transitive (`DocumentFormat.OpenXml.Framework`) | `MIT` | Approved |
| `MimeKit` | `5.0.0` | Direct | `MIT` | Approved |
| `MimeKit.Core` | `5.0.0` | Transitive (`MimeKit`) | `MIT` | Approved |
| `MimeKit.Cryptography` | `5.0.0` | Transitive (`MimeKit`) | `MIT` | Approved |
| `BouncyCastle.Cryptography` | `2.7.0` | Transitive (`MimeKit.Cryptography`) | `MIT` | Approved |
| `System.Security.Cryptography.Pkcs` | `10.0.14` | Transitive (`MimeKit.Cryptography`) | `MIT` | Approved |
| `MsgReader` | `6.2.1` | Direct | `MIT` | Approved |
| `OpenMcdf` | `3.4.0` | Transitive (`MsgReader`) | `MPL-2.0` | Approved (weak-copyleft library) |
| `UTF.Unknown` | `2.8.0` | Transitive (`MsgReader`) | `MPL-1.1` | Approved (weak-copyleft library) |
| `RtfPipe` | `2.0.7677.4303` | Transitive (`MsgReader`) | `MIT` (upstream `erdomke/RtfPipe`; nuspec omits `<license>`) | Approved |
| `Microsoft.IO.RecyclableMemoryStream` | `4.0.1` | Transitive (`MsgReader`) | `MIT` | Approved |
| `Microsoft.Maui.Graphics` | `10.0.120` | Transitive (`MsgReader`) | `MIT` | Approved |
| `YamlDotNet` | `18.1.0` | Direct | `MIT` | Approved |

## New Direct Packages (`Hemou.Infrastructure.Tests` — Test Fixtures Only)

| Package | Version | Direct / Transitive | License | Status |
| :--- | :--- | :--- | :--- | :--- |
| `DocumentFormat.OpenXml` | `3.5.1` | Direct | `MIT` | Approved |
| `MimeKit` | `5.0.0` | Direct | `MIT` | Approved |

## Security Audit

- `dotnet restore` with `TreatWarningsAsErrors=true` and NuGet vulnerability auditing (`NU1901`–`NU1904`) passed with **0 advisories** across all 16 projects in `Hemou.slnx`.
