using System;
using System.Collections;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DotNetFrameworkWindowsApp.Services;

/// <summary>
/// Resolves the mounted directory for a bound <c>block-storage</c> service from
/// <c>VCAP_SERVICES</c> (or the file at <c>VCAP_SERVICES_FILE_PATH</c>), then <c>volume_mounts</c>
/// or optional <c>Web.config</c> override for local dev.
/// </summary>
public static class BlockStorageVolumeProvider
{
    public const string ServiceLabel = "block-storage";

    private static readonly Regex ContainerDirRegex = new(
        @"""container_dir""\s*:\s*""([^""]+)""",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string TryGetMountDirectory() =>
        TryGetMountDirectory(out _);

    /// <summary>
    /// When mount resolution fails, <paramref name="resolutionNotes"/> explains what was tried (no secrets).
    /// </summary>
    public static string TryGetMountDirectory(out string resolutionNotes)
    {
        resolutionNotes = null;

        var configured = ConfigurationManager.AppSettings["BlockStorageMountOverride"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            resolutionNotes = "Used Web.config BlockStorageMountOverride.";
            return configured.Trim();
        }

        var vcapJson = TryLoadVcapServicesJson(out var vcapSource);
        if (string.IsNullOrWhiteSpace(vcapJson))
        {
            resolutionNotes =
                "VCAP_SERVICES was empty and VCAP_SERVICES_FILE_PATH was missing, unreadable, or pointed to a missing file.";
            return null;
        }

        try
        {
            var serializer = new JavaScriptSerializer();
            var root = serializer.Deserialize<Dictionary<string, object>>(vcapJson);
            if (root == null || root.Count == 0)
            {
                var regexPath = TryExtractContainerDirRegex(vcapJson);
                if (!string.IsNullOrEmpty(regexPath))
                {
                    resolutionNotes = $"Parsed container_dir via regex (vcap from {vcapSource}).";
                    return regexPath;
                }

                resolutionNotes = $"VCAP JSON deserialized to an empty object (source: {vcapSource}).";
                return null;
            }

            var blockKey = root.Keys.FirstOrDefault(k =>
                k.Equals(ServiceLabel, StringComparison.OrdinalIgnoreCase));
            if (blockKey != null)
            {
                var m = ExtractMountFromServiceInstances(root[blockKey]);
                if (!string.IsNullOrEmpty(m))
                {
                    resolutionNotes = $"Resolved from structured JSON, service key '{blockKey}' (vcap from {vcapSource}).";
                    return m;
                }
            }

            foreach (var value in root.Values)
            {
                var m = ExtractMountFromInstancesMatchingBlockStorage(value);
                if (!string.IsNullOrEmpty(m))
                {
                    resolutionNotes = $"Resolved from structured JSON (block-storage-like binding, vcap from {vcapSource}).";
                    return m;
                }
            }

            foreach (var value in root.Values)
            {
                var m = ExtractMountFromServiceInstances(value);
                if (!string.IsNullOrEmpty(m))
                {
                    resolutionNotes = $"Resolved from structured JSON (first volume_mounts, vcap from {vcapSource}).";
                    return m;
                }
            }

            var fallback = TryExtractContainerDirRegex(vcapJson);
            if (!string.IsNullOrEmpty(fallback))
            {
                resolutionNotes = $"Structured parse found no mount; used regex fallback (vcap from {vcapSource}).";
                return fallback;
            }

            resolutionNotes = $"VCAP present from {vcapSource} but no container_dir was found.";
            return null;
        }
        catch (Exception ex)
        {
            var regexPath = TryExtractContainerDirRegex(vcapJson);
            if (!string.IsNullOrEmpty(regexPath))
            {
                resolutionNotes =
                    $"JavaScriptSerializer failed ({ex.GetType().Name}); used regex fallback (vcap from {vcapSource}).";
                return regexPath;
            }

            resolutionNotes = $"JavaScriptSerializer failed ({ex.GetType().Name}: {ex.Message}); regex found no container_dir.";
            return null;
        }
    }

    /// <summary>
    /// Inline <c>VCAP_SERVICES</c> first, then file at <c>VCAP_SERVICES_FILE_PATH</c> (Diego file-based bindings).
    /// </summary>
    private static string TryLoadVcapServicesJson(out string source)
    {
        var inline = Environment.GetEnvironmentVariable("VCAP_SERVICES");
        if (!string.IsNullOrWhiteSpace(inline))
        {
            source = "VCAP_SERVICES env";
            return inline;
        }

        var path = Environment.GetEnvironmentVariable("VCAP_SERVICES_FILE_PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            source = "none";
            return null;
        }

        try
        {
            if (!File.Exists(path))
            {
                source = $"VCAP_SERVICES_FILE_PATH (missing file: {path})";
                return null;
            }

            source = "VCAP_SERVICES_FILE_PATH file";
            return File.ReadAllText(path);
        }
        catch
        {
            source = "VCAP_SERVICES_FILE_PATH (read error)";
            return null;
        }
    }

    private static string TryExtractContainerDirRegex(string vcapJson)
    {
        var m = ContainerDirRegex.Match(vcapJson);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string ExtractMountFromInstancesMatchingBlockStorage(object value)
    {
        foreach (var instance in EnumerateInstanceDicts(value))
        {
            var label = GetString(instance, "label");
            var name = GetString(instance, "name");
            if (!LooksLikeBlockStorageService(label) && !LooksLikeBlockStorageService(name))
                continue;

            var m = ExtractMountFromInstance(instance);
            if (!string.IsNullOrEmpty(m))
                return m;
        }

        return null;
    }

    private static bool LooksLikeBlockStorageService(string s)
    {
        if (string.IsNullOrEmpty(s))
            return false;

        return s.IndexOf("block", StringComparison.OrdinalIgnoreCase) >= 0
               && s.IndexOf("storage", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string ExtractMountFromServiceInstances(object value)
    {
        foreach (var instance in EnumerateInstanceDicts(value))
        {
            var m = ExtractMountFromInstance(instance);
            if (!string.IsNullOrEmpty(m))
                return m;
        }

        return null;
    }

    private static IEnumerable<Dictionary<string, object>> EnumerateInstanceDicts(object value)
    {
        foreach (var item in EnumerateListObjects(value))
        {
            if (item is Dictionary<string, object> d)
                yield return d;
        }
    }

    private static IEnumerable<object> EnumerateListObjects(object value)
    {
        switch (value)
        {
            case null:
                yield break;
            case ArrayList raw:
                foreach (var item in raw)
                    yield return item;
                yield break;
            case object[] arr:
                foreach (var item in arr)
                    yield return item;
                yield break;
            case IList list:
                foreach (var item in list)
                    yield return item;
                yield break;
        }
    }

    private static string ExtractMountFromInstance(Dictionary<string, object> instance)
    {
        if (instance.TryGetValue("volume_mounts", out var mountsObj))
        {
            foreach (var mountObj in EnumerateListObjects(mountsObj))
            {
                if (mountObj is not Dictionary<string, object> mount)
                    continue;

                var dir = GetString(mount, "container_dir");
                if (!string.IsNullOrEmpty(dir))
                    return dir;
            }
        }

        if (!instance.TryGetValue("credentials", out var credsObj) || credsObj is not Dictionary<string, object> creds)
            return null;

        foreach (var key in new[] { "container_dir", "mount_path", "mountPath", "path", "volume_path" })
        {
            var v = GetString(creds, key);
            if (!string.IsNullOrEmpty(v))
                return v;
        }

        return null;
    }

    private static string GetString(Dictionary<string, object> d, string key)
    {
        if (!d.TryGetValue(key, out var o) || o == null)
            return null;

        return Convert.ToString(o);
    }
}
