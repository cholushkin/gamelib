
#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor.PackageManager;
using UnityEngine;
using Debug = UnityEngine.Debug;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace GameLib.Editor
{
    // Switches GameLib UPM modules between a Local (file:) dependency and
    // their Git remote, by rewriting Packages/manifest.json through Unity's
    // own Package Manager client (UnityEditor.PackageManager.Client), which
    // keeps asset GUIDs and package identity consistent across the switch.
    // Local paths and detected Git remote URLs are remembered per package
    // in UserSettings (machine-local, not committed) so switching back to
    // Local works even after the package has moved to Git.
    public static class PackageSourceSwitcher
    {
        public sealed class SwitchPlan
        {
            public List<(PackageInfo Package, string Specifier)> Eligible { get; } =
                new List<(PackageInfo Package, string Specifier)>();

            public List<(PackageInfo Package, string Reason)> Ineligible { get; } =
                new List<(PackageInfo Package, string Reason)>();
        }

        [Serializable]
        private sealed class SourceRecord
        {
            public string PackageName;
            public string LocalPath;
            public string GitUrl;
        }

        [Serializable]
        private sealed class SourceRecordFile
        {
            public List<SourceRecord> Records = new List<SourceRecord>();
        }

        [Serializable]
        private sealed class PackageJsonNameOnly
        {
            public string name;
        }

        private const string StoreFileName = "UPMUtilsPackageSources.json";

        private static Dictionary<string, SourceRecord> _records;
        private static Task _refreshTask;

        public static bool IsRunning { get; private set; }

        public static event Action SourcesChanged;

        public static readonly string SelfPackageName =
            PackageInfo.FindForAssembly(
                Assembly.GetExecutingAssembly())?.name;

        public static bool IsSelfPackage(PackageInfo package)
        {
            return package != null &&
                   !string.IsNullOrEmpty(SelfPackageName) &&
                   string.Equals(
                       package.name, SelfPackageName, StringComparison.Ordinal);
        }

        public static string GetPackagesDirectory()
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, "Packages");
        }

        public static bool TryGetKnownGitUrl(string packageName, out string url)
        {
            url = null;

            if (Records.TryGetValue(packageName, out var record) &&
                !string.IsNullOrEmpty(record.GitUrl))
            {
                url = record.GitUrl;
                return true;
            }

            return false;
        }

        public static bool TryGetKnownLocalPath(string packageName, out string path)
        {
            path = null;

            if (Records.TryGetValue(packageName, out var record) &&
                !string.IsNullOrEmpty(record.LocalPath))
            {
                path = record.LocalPath;
                return true;
            }

            return false;
        }

        // Updates the remembered Local path and Git remote URL of every
        // currently Local/Embedded GameLib module. Concurrent callers share
        // the refresh already in progress.
        public static Task RefreshKnownSourcesAsync()
        {
            if (_refreshTask == null || _refreshTask.IsCompleted)
                _refreshTask = RefreshKnownSourcesInternalAsync();

            return _refreshTask;
        }

        private static async Task RefreshKnownSourcesInternalAsync()
        {
            bool changed = false;

            foreach (var module in GameLibModuleScanner.Modules)
            {
                var package = module.Package;

                bool isLocal =
                    package.source == PackageSource.Local ||
                    package.source == PackageSource.Embedded;

                if (!isLocal || string.IsNullOrEmpty(package.resolvedPath))
                    continue;

                string absolutePath = Path.GetFullPath(package.resolvedPath)
                    .Replace('\\', '/');

                var record = GetOrCreateRecord(package.name);

                if (!string.Equals(
                        record.LocalPath, absolutePath, StringComparison.Ordinal))
                {
                    record.LocalPath = absolutePath;
                    changed = true;
                }

                string url = await PullLocalUPMPackages.TryGetRemoteUrlAsync(
                    package.resolvedPath);

                if (!string.IsNullOrEmpty(url) &&
                    !string.Equals(record.GitUrl, url, StringComparison.Ordinal))
                {
                    record.GitUrl = url;
                    changed = true;
                }
            }

            if (changed)
            {
                SaveRecords();
                SourcesChanged?.Invoke();
            }
        }

        public static bool TryGetGitSwitch(
            PackageInfo package, out string specifier, out string reason)
        {
            specifier = null;
            reason = null;

            bool isLocal =
                package.source == PackageSource.Local ||
                package.source == PackageSource.Embedded;

            if (!isLocal)
            {
                reason = "Package is not currently Local.";
                return false;
            }

            if (!TryGetKnownGitUrl(package.name, out string url))
            {
                reason = "No Git remote found for this package. " +
                         "Is its folder a Git repository with a remote?";
                return false;
            }

            if (!LooksLikeGitUrl(url))
            {
                reason = $"Remembered Git URL looks invalid: {url}";
                return false;
            }

            specifier = url;
            return true;
        }

        public static bool TryGetLocalSwitch(
            PackageInfo package,
            string packagesDirectory,
            out string specifier,
            out string reason)
        {
            specifier = null;
            reason = null;

            if (package.source != PackageSource.Git)
            {
                reason = "Package is not currently Git-sourced.";
                return false;
            }

            if (!TryGetKnownLocalPath(package.name, out string localPath))
            {
                reason = "No local checkout path remembered for this package.";
                return false;
            }

            if (!Directory.Exists(localPath))
            {
                reason = $"Remembered local path no longer exists: {localPath}";
                return false;
            }

            if (!TryReadPackageJsonName(localPath, out string nameInManifest) ||
                !string.Equals(nameInManifest, package.name, StringComparison.Ordinal))
            {
                reason = "The local folder's package.json name does not match.";
                return false;
            }

            specifier = "file:" + MakeRelativeFileSpecifier(packagesDirectory, localPath);
            return true;
        }

        public static SwitchPlan BuildPlan(IEnumerable<PackageInfo> packages, bool toGit)
        {
            var plan = new SwitchPlan();
            string packagesDirectory = GetPackagesDirectory();

            foreach (var package in packages)
            {
                string specifier;
                string reason;

                bool ok = toGit
                    ? TryGetGitSwitch(package, out specifier, out reason)
                    : TryGetLocalSwitch(package, packagesDirectory, out specifier, out reason);

                if (ok)
                    plan.Eligible.Add((package, specifier));
                else
                    plan.Ineligible.Add((package, reason));
            }

            return plan;
        }

        // Status of the side of the switch that would be "left behind":
        // the current Local checkout when switching to Git, or the
        // remembered Local checkout when switching back from Git.
        public static Task<PullLocalUPMPackages.PackageGitStatus> CheckStatusBeforeSwitchAsync(
            PackageInfo package, bool toGit)
        {
            if (toGit)
                return PullLocalUPMPackages.CheckPackageAsync(package);

            if (TryGetKnownLocalPath(package.name, out string localPath) &&
                Directory.Exists(localPath))
                return PullLocalUPMPackages.CheckPathAsync(localPath, package.name);

            return Task.FromResult<PullLocalUPMPackages.PackageGitStatus>(null);
        }

        public static Task<bool> SwitchAsync(
            IReadOnlyList<(PackageInfo Package, string Specifier)> targets)
        {
            if (targets == null || targets.Count == 0)
                return Task.FromResult(false);

            var adds = new string[targets.Count];

            for (int i = 0; i < targets.Count; i++)
                adds[i] = $"{targets[i].Package.name}@{targets[i].Specifier}";

            return AddPackagesAsync(adds, "Switched");
        }

        public static List<PackageInfo> GetGitPackages(IEnumerable<PackageInfo> packages)
        {
            var result = new List<PackageInfo>();

            foreach (var package in packages)
            {
                if (package != null &&
                    package.source == PackageSource.Git &&
                    !string.IsNullOrEmpty(package.packageId))
                    result.Add(package);
            }

            return result;
        }

        // Re-adding a Git package with its own URL makes UPM fetch the
        // latest commit of that URL and rewrite its packages-lock.json entry.
        public static Task<bool> UpdateGitPackagesAsync(IReadOnlyList<PackageInfo> packages)
        {
            if (packages == null || packages.Count == 0)
                return Task.FromResult(false);

            var adds = new string[packages.Count];

            for (int i = 0; i < packages.Count; i++)
                adds[i] = packages[i].packageId;

            return AddPackagesAsync(adds, "Updated");
        }

        private static async Task<bool> AddPackagesAsync(string[] adds, string doneVerb)
        {
            if (IsRunning)
            {
                Debug.LogWarning(
                    "[UPM Switch] Another switch operation is already running.");
                return false;
            }

            IsRunning = true;
            SourcesChanged?.Invoke();

            try
            {
                Debug.Log(
                    "[UPM Switch] Updating manifest for:\n" +
                    string.Join("\n", adds));

                var request = Client.AddAndRemove(adds, null);

                while (!request.IsCompleted)
                    await Task.Yield();

                if (request.Status == StatusCode.Failure)
                {
                    Debug.LogError(
                        $"[UPM Switch] Failed: {request.Error?.message}");
                    return false;
                }

                Debug.Log(
                    $"[UPM Switch] {doneVerb} {adds.Length} package(s). " +
                    "Unity will resolve and recompile as needed.");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
            finally
            {
                IsRunning = false;
                SourcesChanged?.Invoke();
            }
        }

        private static bool LooksLikeGitUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return false;

            return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                   url.StartsWith("git@", StringComparison.OrdinalIgnoreCase) ||
                   url.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryReadPackageJsonName(string packageDirectory, out string name)
        {
            name = null;

            try
            {
                string path = Path.Combine(packageDirectory, "package.json");

                if (!File.Exists(path))
                    return false;

                var parsed = JsonUtility.FromJson<PackageJsonNameOnly>(
                    File.ReadAllText(path));

                name = parsed?.name;
                return !string.IsNullOrEmpty(name);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
        }

        // Relative "file:" specifier from the Packages folder to the local
        // package checkout, so manifest.json keeps using portable relative
        // paths (as it already does for every other local dependency)
        // instead of a path baked to this one machine's drive layout.
        private static string MakeRelativeFileSpecifier(string fromDirectory, string toDirectory)
        {
            string from = Path.GetFullPath(fromDirectory).Replace('\\', '/');
            if (!from.EndsWith("/"))
                from += "/";

            string to = Path.GetFullPath(toDirectory).Replace('\\', '/');
            if (!to.EndsWith("/"))
                to += "/";

            var fromUri = new Uri(from);
            var toUri = new Uri(to);

            string relative = Uri.UnescapeDataString(
                fromUri.MakeRelativeUri(toUri).ToString());

            return relative.TrimEnd('/');
        }

        private static Dictionary<string, SourceRecord> Records
        {
            get
            {
                if (_records == null)
                    LoadRecords();

                return _records;
            }
        }

        private static SourceRecord GetOrCreateRecord(string packageName)
        {
            if (!Records.TryGetValue(packageName, out var record))
            {
                record = new SourceRecord { PackageName = packageName };
                Records[packageName] = record;
            }

            return record;
        }

        private static string GetStorePath()
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, "UserSettings", StoreFileName);
        }

        private static void LoadRecords()
        {
            _records = new Dictionary<string, SourceRecord>(
                StringComparer.OrdinalIgnoreCase);

            try
            {
                string path = GetStorePath();

                if (!File.Exists(path))
                    return;

                var file = JsonUtility.FromJson<SourceRecordFile>(
                    File.ReadAllText(path));

                if (file?.Records == null)
                    return;

                foreach (var record in file.Records)
                {
                    if (!string.IsNullOrEmpty(record.PackageName))
                        _records[record.PackageName] = record;
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private static void SaveRecords()
        {
            try
            {
                string path = GetStorePath();
                Directory.CreateDirectory(Path.GetDirectoryName(path));

                var file = new SourceRecordFile
                {
                    Records = new List<SourceRecord>(Records.Values)
                };

                File.WriteAllText(path, JsonUtility.ToJson(file, true));
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }
    }
}

#endif
