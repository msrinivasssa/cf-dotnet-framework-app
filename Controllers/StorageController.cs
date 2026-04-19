using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Web.Http;
using DotNetFrameworkWindowsApp.Services;

namespace DotNetFrameworkWindowsApp.Controllers;

/// <summary>
/// Uses the directory injected by a bound <see cref="BlockStorageVolumeProvider.ServiceLabel"/> service instance.
/// </summary>
[RoutePrefix("api/storage")]
public class StorageController : ApiController
{
    private const string AppDataSubdir = "dotnet-framework-windows-app";

    [HttpGet]
    [Route("")]
    public IHttpActionResult GetStatus()
    {
        var mount = BlockStorageVolumeProvider.TryGetMountDirectory(out var resolutionNotes);
        if (string.IsNullOrEmpty(mount))
        {
            return Ok(new
            {
                bound = false,
                message =
                    "No mount path found. Bind a block-storage service instance to this app (see README), " +
                    "or set appSetting BlockStorageMountOverride for local testing.",
                resolution = resolutionNotes
            });
        }

        var mountExists = Directory.Exists(mount);
        string[] sampleEntries = Array.Empty<string>();
        if (mountExists)
        {
            try
            {
                sampleEntries = Directory.GetFileSystemEntries(mount).Take(25).Select(Path.GetFileName).ToArray();
            }
            catch (Exception ex)
            {
                return Content(HttpStatusCode.OK, new
                {
                    bound = true,
                    mountPath = mount,
                    mountExists = true,
                    listError = ex.Message
                });
            }
        }

        var appData = GetAppDataDirectory(mount);
        var markerPath = Path.Combine(appData, "marker.txt");
        string markerContent = null;
        if (File.Exists(markerPath))
        {
            try
            {
                markerContent = File.ReadAllText(markerPath);
            }
            catch
            {
                markerContent = "(could not read marker.txt)";
            }
        }

        return Ok(new
        {
            bound = true,
            mountPath = mount,
            mountExists,
            sampleEntries,
            appDataPath = appData,
            markerFile = markerPath,
            markerContent
        });
    }

    [HttpPost]
    [Route("write-marker")]
    public IHttpActionResult WriteMarker()
    {
        var mount = BlockStorageVolumeProvider.TryGetMountDirectory(out var resolutionNotes);
        if (string.IsNullOrEmpty(mount))
            return Content(HttpStatusCode.BadRequest,
                new
                {
                    error = "No block-storage mount resolved. Bind the service or set BlockStorageMountOverride.",
                    resolution = resolutionNotes
                });

        if (!Directory.Exists(mount))
            return Content(HttpStatusCode.BadRequest, new { error = $"Mount path does not exist: {mount}" });

        var appData = GetAppDataDirectory(mount);
        Directory.CreateDirectory(appData);

        var path = Path.Combine(appData, "marker.txt");
        var payload =
            $"Written at {DateTime.UtcNow:O} UTC\r\nMachine: {Environment.MachineName}\r\nOS: {Environment.OSVersion}\r\n";
        File.WriteAllText(path, payload);

        return Ok(new { written = path, bytes = payload.Length });
    }

    private static string GetAppDataDirectory(string mountRoot) =>
        Path.Combine(mountRoot, AppDataSubdir);
}
