# OSDU C# Client

[![SCM Compliance](https://scm-compliance-api.radix.equinor.com/repos/equinor/ee3bb3b0-3485-4f5c-b37c-864b29c84914/badge)](https://developer.equinor.com/governance/scm-policy/)

This project is a C# client library for [OSDU](https://osduforum.org/) services, automatically generated from OpenAPI specifications using [Microsoft Kiota](https://github.com/microsoft/kiota).

It provides typed, async clients for various OSDU core services, allowing for easy integration with OSDU APIs in .NET applications.

## Prerequisites

- .NET 10 or .NET 11

Both client packages target .NET 10 (LTS) and .NET 11. Version 4.0 targeted .NET 11
only, so applications on .NET 10 need 3.x or 4.1 and later. Building this repository
needs the [.NET 11 SDK](https://dotnet.microsoft.com/download) and, to run the tests
for both targets, the .NET 10 runtime.

For regenerating clients locally:

- [Kiota CLI](https://learn.microsoft.com/en-us/openapi/kiota/install), pinned in the repository's local tool manifest:

  ```sh
  dotnet tool restore
  ```

- Python 3.10+

## Installation

```sh
dotnet add package Equinor.OsduCsharpClient
```

The packages are published to [nuget.org](https://www.nuget.org/packages/Equinor.OsduCsharpClient),
so no extra feed or token is needed. Releases also go to
[GitHub Packages](https://github.com/equinor/osdu-csharp-client/packages), which holds every
version from before the packages were on nuget.org.

### Authentication packages

The core `Equinor.OsduCsharpClient` package is authentication-agnostic: it depends only
on your `ITokenProvider` implementation and pulls in **no** identity library of its own.
This keeps the SDK from pinning an MSAL version that could clash with your application's,
and removes it as a supply-chain surface you don't control.

You supply auth in one of two ways:

- **Bring your own** — implement `ITokenProvider` (a single `GetTokenAsync` method), or use
  the built-in `StaticTokenProvider` when you already hold a token.
- **Use the optional MSAL package** — install `Equinor.OsduCsharpClient.Msal` for ready-made
  MSAL providers (`MsalInteractiveTokenProvider`, `MsalDeviceFlowTokenProvider`,
  `MsalClientCredentialsTokenProvider`) with OS-encrypted token caching. MSAL is then a
  dependency you own and can update independently of this SDK.

  ```sh
  dotnet add package Equinor.OsduCsharpClient.Msal
  ```

## Quick Start

The `OsduClient` facade handles token acquisition (via the `ITokenProvider` you pass) and
`data-partition-id` injection automatically. This example uses the optional MSAL package:

```csharp
using Equinor.OsduCsharpClient.Facade;
using Equinor.OsduCsharpClient.Facade.Auth; // ITokenProvider
using Equinor.OsduCsharpClient.Msal;        // MsalInteractiveTokenProvider (separate package)
using Equinor.OsduCsharpClient.Search.Models;
using Microsoft.Extensions.Configuration;

var config = OsduConfig.FromConfiguration(builder.Configuration);
using var osdu = new OsduClient(config, new MsalInteractiveTokenProvider(config));

var result = await osdu.Search.Query.PostAsync(
    new QueryRequest
    {
        Kind = new QueryRequest.QueryRequest_kind
        {
            QueryRequestKindString = "osdu:wks:work-product-component--WellLog:*"
        },
        Query = "*",
        Limit = 10,
        ReturnedFields = ["id", "kind", "createTime"],
    });

if (result?.Results is not null)
{
    foreach (var record in result.Results)
        Console.WriteLine(record.AdditionalData["id"]);
}
```

`OsduConfig.FromConfiguration(IConfiguration)` binds the `Osdu` section (`Server`, `DataPartitionId`, `Authority`, `ClientId`, `Scopes`) from any standard .NET configuration source — `appsettings.json`, environment variables (`Osdu__Server`), user secrets, etc. See [docs/environment-and-tests.md](https://github.com/equinor/osdu-csharp-client/blob/main/docs/environment-and-tests.md) for setup.

Only `Server` and `DataPartitionId` are required by the core configuration. The MSAL
providers additionally require `Authority`, `ClientId`, and `Scopes`; custom or static
token providers do not. Read-only HTTP retries are disabled by default; see
[retry policy](https://github.com/equinor/osdu-csharp-client/blob/main/docs/usage.md#read-only-retries) for the explicit opt-in and limits.

For low-level usage (constructing service clients directly with a raw adapter), see [docs/usage.md](https://github.com/equinor/osdu-csharp-client/blob/main/docs/usage.md).

Wellbore DDMS bulk data (well-log curves) can be read and written as Parquet via `osdu.WellboreDdmsBulk` — including chunked session writes for large datasets. See [docs/usage.md](https://github.com/equinor/osdu-csharp-client/blob/main/docs/usage.md#wellbore-ddms-parquet-bulk-data).

## Typed schema models (optional companion)

This client keeps each record's free-form `data` block as an `UntypedNode`, matching the canonical OSDU `Map<String, Object>` model — a single client cannot hard-code every OSDU kind. When you want intellisense and compile-time types for a specific OSDU `kind` and version, pair the client with the companion [`equinor/osdu-csharp-models`](https://github.com/equinor/osdu-csharp-models) (`Equinor.Osdu.Models`) library. It provides typed POCOs for `work-product-component`, `master-data`, and `dataset` entity types that bridge into a record envelope through the client's `ToUntypedNode()` / `Deserialize<T>()` extensions — no changes to the client required.

```csharp
using V15 = Osdu.Models.WorkProductComponent.WellLog.V1_5_0;
using Equinor.OsduCsharpClient.Facade; // ToUntypedNode() / Deserialize<T>()

// Read: envelope from the client, data as a typed schema POCO.
var record = await osdu.WellboreDdms.Ddms.V3.Welllogs[id].GetAsync();
V15.Data data = record.Data.Deserialize<V15.Data>(); // UntypedNode → POCO
Console.WriteLine(data.Name);                         // typed property, not data["name"]

// Write: author the data as a POCO, bridge back to the envelope.
record.Data = data.ToUntypedNode();                   // POCO → UntypedNode
```

Runnable, end-to-end examples combining both libraries live in the separate [`equinor/osdu-csharp-samples`](https://github.com/equinor/osdu-csharp-samples) repository — covering search, get, versioning, reference navigation, bulk-data read/write, and typed WellLog ingestion.

## Available Services

| Namespace                                   | Service                    |
| ------------------------------------------- | -------------------------- |
| `OsduCsharpClient.CrsCatalog`               | CRS Catalog                |
| `OsduCsharpClient.CrsConversion`            | CRS Conversion             |
| `OsduCsharpClient.Dataset`                  | Dataset                    |
| `OsduCsharpClient.Entitlements`             | Entitlements               |
| `OsduCsharpClient.File`                     | File                       |
| `OsduCsharpClient.Indexer`                  | Indexer                    |
| `OsduCsharpClient.Legal`                    | Legal                      |
| `OsduCsharpClient.Notification`             | Notification               |
| `OsduCsharpClient.Partition`                | Partition                  |
| `OsduCsharpClient.Policy`                   | Policy                     |
| `OsduCsharpClient.Register`                 | Register                   |
| `OsduCsharpClient.SchemaService`             | Schema                     |
| `OsduCsharpClient.Search`                   | Search                     |
| `OsduCsharpClient.Storage`                  | Storage                    |
| `OsduCsharpClient.UnitV2`                    | Unit v2                    |
| `OsduCsharpClient.UnitV3`                    | Unit v3                    |
| `OsduCsharpClient.WellboreDdms`             | Wellbore DDMS              |
| `OsduCsharpClient.Workflow`                 | Workflow                   |

## Running Tests

Quick run:

```sh
# Run unit tests; integration tests skip unless explicitly enabled
dotnet test OsduCsharpClient.slnx

# Opt in to live integration tests after configuring your OSDU environment
OSDU_RUN_INTEGRATION_TESTS=true dotnet test tests/OsduCsharpClient.IntegrationTests/OsduCsharpClient.IntegrationTests.csproj
```

For configuration setup, optional variables, and detailed test commands, see [docs/environment-and-tests.md](https://github.com/equinor/osdu-csharp-client/blob/main/docs/environment-and-tests.md).

## Development

Quick flow:

```sh
git clone https://github.com/equinor/osdu-csharp-client.git
cd osdu-csharp-client
dotnet tool restore
python3 generate_all.py
dotnet build OsduCsharpClient.slnx
```

For release flow, OpenAPI update steps, response media type normalization, client regeneration, and project structure details, see [docs/development.md](https://github.com/equinor/osdu-csharp-client/blob/main/docs/development.md).

## Documentation

- Environment and tests: [docs/environment-and-tests.md](https://github.com/equinor/osdu-csharp-client/blob/main/docs/environment-and-tests.md)
- Usage examples (including raw JSON access): [docs/usage.md](https://github.com/equinor/osdu-csharp-client/blob/main/docs/usage.md)
- Development and release workflow: [docs/development.md](https://github.com/equinor/osdu-csharp-client/blob/main/docs/development.md)

## Related projects

- [`equinor/osdu-csharp-models`](https://github.com/equinor/osdu-csharp-models) — typed C# domain models (`Equinor.Osdu.Models`) for OSDU record `data` blocks, an opt-in companion to this client.
- [`equinor/osdu-csharp-samples`](https://github.com/equinor/osdu-csharp-samples) — runnable examples showing this client and the schema models used together.

## License

Ref. [License Information](https://github.com/equinor/osdu-csharp-client/blob/main/LICENSE)
