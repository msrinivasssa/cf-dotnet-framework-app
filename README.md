# DotNet Framework Windows App (Cloud Foundry)

Sample ASP.NET Web API app targeting .NET Framework 4.8 for deployment on Cloud Foundry using the **Hosted Web Core (HWC)** buildpack on a **Windows** stack.

## Pushing with `cf push`

The [`manifest.yml`](manifest.yml) sets `path: publish`, so Cloud Foundry uploads the **pre-published** output in the `publish` directory—not the raw source. You must **publish** the app before pushing so that folder exists and contains a valid HWC layout (the project runs a post-publish step to place managed assemblies under `bin\`, as HWC expects).

From the repository root:

```bash
dotnet publish DotNetFrameworkWindowsApp.csproj -c Release -o publish
cf push
```

Publishing compiles the app and writes artifacts into `publish`. `cf push` then stages that folder using the buildpack named in the manifest.

## Block storage (`block-storage` service)

The app reads the **bound service** from **`VCAP_SERVICES`**, or from the JSON file whose path is in **`VCAP_SERVICES_FILE_PATH`** when Diego uses file-based bindings (common when the HWC worker process does not inherit the large inline env var). It then uses **`volume_mounts`** (typically `container_dir`) as the directory for durable files. It prefers the marketplace offering labeled **`block-storage`**; if your broker uses a different label, it still tries other bindings that look like block storage, then any binding that exposes `volume_mounts`.

**Important — [`manifest.yml`](manifest.yml) does not bind block storage by default.** Listing a volume-backed service under `services:` forces Diego to place the app only on cells that run the broker’s **volume driver**. Many foundations only register that driver on **Linux** cells, while this app needs **Windows** + HWC. In that case you will see:

```text
Error starting instances: 'found no compatible cell with required volume drivers'
```

**Ways to proceed:** (1) Ask platform operations whether **Windows Diego cells** support the `block-storage` driver for your stack; if yes, you can uncomment `services:` in the manifest or `cf bind-service` after push. (2) If volumes are Linux-only, use a Linux .NET app (for example `dotnet_core_buildpack`) for block storage, or keep this HWC app without a volume binding.

**Typical workflow when Windows + driver is supported**

1. Push and start the app **without** a volume in the manifest (default in this repo).

   ```bash
   dotnet publish DotNetFrameworkWindowsApp.csproj -c Release -o publish
   cf push
   ```

2. Create a service instance (plan from marketplace, e.g. `on-demand-1024`):

   ```bash
   cf create-service block-storage on-demand-1024 sample-block-storage-svc
   ```

3. Bind and restage/restart (only if placement succeeds — i.e. a compatible cell exists):

   ```bash
   cf bind-service dotnet-framework-windows-app sample-block-storage-svc
   cf restage dotnet-framework-windows-app
   ```

   Some brokers require bind parameters (follow your platform’s docs), for example:

   ```bash
   cf bind-service dotnet-framework-windows-app sample-block-storage-svc -c '{"mount":"/var/volume"}'
   ```

4. After a successful bind, `VCAP_SERVICES` / `VCAP_SERVICES_FILE_PATH` will include `volume_mounts`; use `GET /api/storage` to verify.

**HTTP API (after deploy)**

- `GET /api/storage` — whether a mount was resolved, path, and a short directory listing; reads `marker.txt` under `dotnet-framework-windows-app/` on the volume if present.
- `POST /api/storage/write-marker` — creates `dotnet-framework-windows-app/marker.txt` on the volume (proves read/write).

**Local development**

Set `BlockStorageMountOverride` in [`Web.config`](Web.config) to an absolute path on your machine instead of using `VCAP_SERVICES`.

**Windows stack**

Confirm with your platform team that **block-storage volume mounts are supported on Windows Diego** for your stack. If volumes are only supported on Linux cells, you would need a Linux-targeted app (for example .NET on the `dotnet_core_buildpack`) to use the same broker pattern. Until that is true for your foundation, deploy this HWC app **without** binding block storage in the manifest so instances can schedule.

## Cloud Foundry requirements

- **Windows cells**: the manifest uses `stack: windows2022`. Your foundation must provide a matching Windows stack (adjust `stack` if your environment uses a different name).
- **HWC buildpack**: `buildpack: hwc_buildpack` must be available on the foundation, or replace it with the buildpack name or URL your platform documents.

## Building on macOS

This project targets **.NET Framework 4.8** (`net48`). If `dotnet publish` fails on macOS (missing reference assemblies or targets), publish on **Windows** or in CI on a Windows runner, then run `cf push` from a copy of the repo that includes the generated `publish` folder.
