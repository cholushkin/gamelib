
#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using Debug = UnityEngine.Debug;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace GameLib.Editor
{
    public class UPMUtilsWindow : EditorWindow
    {
        private const float StatusCellWidth = 128f;
        private const float StatusGridWidth = StatusCellWidth * 2f;
        private const float IconColumnWidth = 72f;
        private const int SourceLocationMaxChars = 58;
        private const float ExpandArrowSize = 16f;

        private Vector2 _scrollPosition;

        private readonly HashSet<string> _expandedModules =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Color LocalSourceColor =
            new Color(0.20f, 0.40f, 0.70f);

        private static readonly Color GitSourceColor =
            new Color(0.55f, 0.30f, 0.65f);

        private static readonly Color StatusInactiveColor =
            new Color(0.5f, 0.5f, 0.5f);

        private static readonly Color StatusGoodColor =
            new Color(0.25f, 0.70f, 0.30f);

        private static readonly Color StatusBadColor =
            new Color(0.80f, 0.25f, 0.25f);

        private static readonly Color TagColor =
            new Color(0.95f, 0.65f, 0.20f);

        private static GUIStyle _richMiniLabelStyle;
        private static GUIStyle _statusGreyStyle;
        private static GUIStyle _statusGoodStyle;
        private static GUIStyle _statusBadStyle;
        private static GUIStyle _richTagsStyle;
        private static GUIStyle _expandArrowStyle;

        [MenuItem("GameLib/UPM Utils/UPM Utils...")]
        public static void Open()
        {
            GetWindow<UPMUtilsWindow>("UPM Utils");
        }

        private void OnEnable()
        {
            Selection.selectionChanged += Repaint;
            PullLocalUPMPackages.StatusChanged += Repaint;
            PackageSourceSwitcher.SourcesChanged += Repaint;

            // Automatically inspect packages when first opened.
            EditorApplication.delayCall += CheckOnOpen;
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= Repaint;
            PullLocalUPMPackages.StatusChanged -= Repaint;
            PackageSourceSwitcher.SourcesChanged -= Repaint;
            EditorApplication.delayCall -= CheckOnOpen;
        }

        private void CheckOnOpen()
        {
            if (!this)
                return;

            if (!GameLibModuleScanner.HasScanned)
            {
                GameLibModuleScanner.Scan();
                _ = PackageSourceSwitcher.RefreshKnownSourcesAsync();
            }

            if (PullLocalUPMPackages.IsRunning ||
                PullLocalUPMPackages.HasCachedStatuses)
                return;

            CheckAll();
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(8);

            DrawSamplesSection();

            EditorGUILayout.Space(12);

            DrawPackagesSection();
        }

        private void DrawSamplesSection()
        {
            EditorGUILayout.LabelField(
                "Samples", EditorStyles.boldLabel);

            bool hasSample =
                PushSampleBackToPackage.TryFindSelectedSample(out _);

            EditorGUILayout.HelpBox(
                "Select an imported sample under Assets/Samples " +
                "in the Project window.",
                MessageType.Info);

            using (new EditorGUI.DisabledScope(!hasSample))
            {
                if (GUILayout.Button(
                    "Push Selected Sample Back to Package",
                    GUILayout.Height(28)))
                {
                    PushSampleBackToPackage.PushSelected();
                }
            }
        }

        private void DrawPackagesSection()
        {
            EditorGUILayout.LabelField(
                "GameLib Modules (UPM)", EditorStyles.boldLabel);

            using (new EditorGUI.DisabledScope(
                PullLocalUPMPackages.IsRunning || PackageSourceSwitcher.IsRunning))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(
                        "Pull All from Git",
                        GUILayout.Height(30)))
                    {
                        PullAll();
                    }

                    if (GUILayout.Button(
                        "Status Check",
                        GUILayout.Height(30)))
                    {
                        CheckAll();
                    }
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(
                        "Switch All to Git",
                        GUILayout.Height(26)))
                    {
                        SwitchAllToGit();
                    }

                    if (GUILayout.Button(
                        "Switch All to Local",
                        GUILayout.Height(26)))
                    {
                        SwitchAllToLocal();
                    }
                }

                if (GUILayout.Button(
                    new GUIContent(
                        "Update Git Modules to Latest",
                        "Fetch the latest commit of every Git-sourced " +
                        "module and update packages-lock.json."),
                    GUILayout.Height(26)))
                {
                    UpdateGitModules();
                }
            }

            if (PullLocalUPMPackages.IsRunning || PackageSourceSwitcher.IsRunning)
            {
                EditorGUILayout.HelpBox(
                    "A UPM operation is running. " +
                    "Check Unity Console for details.",
                    MessageType.Info);
            }

            EditorGUILayout.Space(6);

            _scrollPosition = EditorGUILayout.BeginScrollView(
                _scrollPosition);

            int count = 0;

            foreach (var module in GameLibModuleScanner.Modules)
            {
                count++;
                DrawPackage(module);
            }

            if (count == 0)
            {
                EditorGUILayout.HelpBox(
                    GameLibModuleScanner.HasScanned
                        ? "No GameLib modules found among local or " +
                          "Git-installed UPM packages."
                        : "Scanning packages for GameLib module " +
                          "manifests...",
                    MessageType.Info);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawPackage(GameLibModuleScanner.ModuleInfo module)
        {
            var package = module.Package;

            bool isLocal =
                package.source == PackageSource.Local ||
                package.source == PackageSource.Embedded;

            bool isExpanded = _expandedModules.Contains(package.name);

            using (new EditorGUILayout.VerticalScope(
                EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUILayout.VerticalScope())
                    {
                        DrawPackageInfo(module, isLocal);
                    }

                    using (new EditorGUILayout.VerticalScope(
                        GUILayout.Width(StatusGridWidth)))
                    {
                        DrawStatusGrid(package, isLocal);
                    }

                    DrawManifestIconColumn(module, isExpanded);
                }

                if (isExpanded)
                    DrawModuleDetails(module);
            }
        }

        // Two compact lines (title+id+version, source+location) kept short
        // on purpose: the status grid and full-height icon beside this
        // column stretch to match whichever sibling ends up taller, so the
        // row still lines up without needing an exact line count here.
        private void DrawPackageInfo(
            GameLibModuleScanner.ModuleInfo module,
            bool isLocal)
        {
            var package = module.Package;

            DrawTitleLine(package);
            DrawSourceLine(package, isLocal);

            if (module.HasMultipleManifests)
            {
                EditorGUILayout.HelpBox(
                    $"Multiple module manifests found in this " +
                    $"package ({module.ManifestAssetPaths.Length}). " +
                    "Using the first one found.",
                    MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (isLocal)
                {
                    using (new EditorGUI.DisabledScope(
                        PullLocalUPMPackages.IsRunning))
                    {
                        if (GUILayout.Button(
                            "Pull", GUILayout.Width(65)))
                        {
                            PullPackage(package);
                        }

                        if (GUILayout.Button(
                            "Check", GUILayout.Width(65)))
                        {
                            CheckPackage(package);
                        }
                    }
                }

                if (GUILayout.Button(
                    "Open Folder", GUILayout.Width(100)))
                {
                    EditorUtility.RevealInFinder(
                        package.resolvedPath);
                }

                if (GUILayout.Button(
                    "Copy Path", GUILayout.Width(90)))
                {
                    EditorGUIUtility.systemCopyBuffer =
                        package.resolvedPath;
                }
            }

            DrawSwitchButtons(package, isLocal);
        }

        private static void DrawTitleLine(PackageInfo package)
        {
            string displayName = !string.IsNullOrEmpty(package.displayName)
                ? package.displayName
                : package.name;

            EditorGUILayout.LabelField(
                $"{displayName}  ({package.name} ver.{package.version})",
                EditorStyles.boldLabel);
        }

        private static void DrawSourceLine(PackageInfo package, bool isLocal)
        {
            Color sourceColor = GetSourceColor(package.source);
            string hex = ColorUtility.ToHtmlStringRGB(sourceColor);

            string location = isLocal
                ? package.resolvedPath
                : DescribeGitLocation(package);

            string truncated = TruncateMiddle(location, SourceLocationMaxChars);

            string line =
                $"Source: <color=#{hex}><b>{package.source}</b></color>  " +
                $"\"{truncated}\"";

            if (!isLocal &&
                package.git != null &&
                !string.IsNullOrEmpty(package.git.hash))
            {
                string shortHash = package.git.hash.Length > 7
                    ? package.git.hash.Substring(0, 7)
                    : package.git.hash;

                line += $"  (rev {shortHash})";
            }

            EditorGUILayout.LabelField(
                new GUIContent(line, location), RichMiniLabelStyle);
        }

        private static string DescribeGitLocation(PackageInfo package)
        {
            if (PackageSourceSwitcher.TryGetKnownGitUrl(
                    package.name, out string url))
                return url;

            return !string.IsNullOrEmpty(package.packageId)
                ? package.packageId
                : package.name;
        }

        private static string TruncateMiddle(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) ||
                text.Length <= maxLength ||
                maxLength <= 3)
                return text;

            int keep = maxLength - 3;
            int head = Mathf.CeilToInt(keep / 2f);
            int tail = keep - head;

            return text.Substring(0, head) + "..." +
                   text.Substring(text.Length - tail);
        }

        private void DrawSwitchButtons(PackageInfo package, bool isLocal)
        {
            bool isGit = package.source == PackageSource.Git;

            if (!isLocal && !isGit)
                return;

            bool busy =
                PullLocalUPMPackages.IsRunning ||
                PackageSourceSwitcher.IsRunning;

            using (new EditorGUILayout.HorizontalScope())
            {
                if (isLocal)
                {
                    bool canSwitch = PackageSourceSwitcher.TryGetGitSwitch(
                        package, out _, out string reason);

                    using (new EditorGUI.DisabledScope(busy || !canSwitch))
                    {
                        var content = new GUIContent(
                            "Switch to Git",
                            canSwitch
                                ? "Switch this package to its Git source."
                                : reason);

                        if (GUILayout.Button(content, GUILayout.Width(110)))
                            SwitchToGit(package);
                    }
                }

                if (isGit)
                {
                    bool canSwitch = PackageSourceSwitcher.TryGetLocalSwitch(
                        package,
                        PackageSourceSwitcher.GetPackagesDirectory(),
                        out _,
                        out string reason);

                    using (new EditorGUI.DisabledScope(busy || !canSwitch))
                    {
                        var content = new GUIContent(
                            "Switch to Local",
                            canSwitch
                                ? "Switch this package back to its local checkout."
                                : reason);

                        if (GUILayout.Button(content, GUILayout.Width(110)))
                            SwitchToLocal(package);
                    }
                }
            }
        }

        private static Color GetSourceColor(PackageSource source)
        {
            switch (source)
            {
                case PackageSource.Local:
                case PackageSource.Embedded:
                    return LocalSourceColor;

                case PackageSource.Git:
                    return GitSourceColor;

                default:
                    return StatusInactiveColor;
            }
        }

        // Always exactly 4 rows x 2 columns = 8 status cells, in the same
        // order every frame, so the control count never changes between a
        // Layout and a Repaint pass (a varying tag count there used to
        // corrupt the layout of the row next to it) and so the grid's
        // total height always matches the 4-line info column and the
        // full-height icon beside it.
        private static void DrawStatusGrid(PackageInfo package, bool isLocal)
        {
            GetStatusCells(
                package, isLocal, out var column1, out var column2);

            for (int i = 0; i < 4; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawStatusCell(column1[i]);
                    DrawStatusCell(column2[i]);
                }
            }
        }

        private static void GetStatusCells(
            PackageInfo package,
            bool isLocal,
            out StatusCell[] column1,
            out StatusCell[] column2)
        {
            if (!isLocal)
            {
                column1 = new[]
                {
                    new StatusCell("Managed by UPM", false, true),
                    StatusCell.Empty,
                    StatusCell.Empty,
                    StatusCell.Empty
                };

                column2 = new[]
                {
                    StatusCell.Empty,
                    StatusCell.Empty,
                    StatusCell.Empty,
                    StatusCell.Empty
                };

                return;
            }

            PullLocalUPMPackages.TryGetStatus(package, out var status);

            column1 = new[]
            {
                new StatusCell(
                    "No changes", status?.IsClean ?? false, true),
                new StatusCell(
                    "Not committed changes",
                    status?.HasUncommittedChanges ?? false, false),
                new StatusCell(
                    "Not pushed changes",
                    status?.HasUnpushedChanges ?? false, false),
                new StatusCell(
                    "Not pulled changes",
                    status?.HasUnpulledChanges ?? false, false)
            };

            column2 = new[]
            {
                new StatusCell(
                    "Diverged", status?.IsDiverged ?? false, false),
                new StatusCell(
                    "No upstream",
                    status != null &&
                    status.IsStandaloneRepository &&
                    !status.HasUpstream &&
                    string.IsNullOrEmpty(status.Error), false),
                new StatusCell(
                    "Fetch failed",
                    !string.IsNullOrEmpty(status?.RemoteCheckError), false),
                new StatusCell(
                    "Git error",
                    !string.IsNullOrEmpty(status?.Error), false)
            };
        }

        private static void DrawStatusCell(StatusCell cell)
        {
            GUIStyle style;

            if (!cell.Active)
                style = StatusGreyStyle;
            else if (cell.IsGood)
                style = StatusGoodStyle;
            else
                style = StatusBadStyle;

            EditorGUILayout.LabelField(
                cell.Label, style, GUILayout.Width(StatusCellWidth));
        }

        private readonly struct StatusCell
        {
            public static readonly StatusCell Empty =
                new StatusCell("", false, true);

            public readonly string Label;
            public readonly bool Active;
            public readonly bool IsGood;

            public StatusCell(string label, bool active, bool isGood)
            {
                Label = label;
                Active = active;
                IsGood = isGood;
            }
        }

        private void DrawManifestIconColumn(
            GameLibModuleScanner.ModuleInfo module,
            bool isExpanded)
        {
            Rect rect = GUILayoutUtility.GetRect(
                IconColumnWidth,
                10f,
                GUILayout.Width(IconColumnWidth),
                GUILayout.ExpandHeight(true));

            bool clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);

            var icon = module.Manifest != null
                ? GameLibIconRecolor.GetGreenIcon(module.Manifest.Icon)
                : null;

            if (icon != null)
            {
                var padded = new Rect(
                    rect.x + 4, rect.y + 4,
                    rect.width - 8, rect.height - 8);

                GUI.DrawTexture(padded, icon, ScaleMode.ScaleToFit);
            }

            DrawExpandArrow(rect, isExpanded);

            if (clicked)
                ToggleExpanded(module.Package.name);
        }

        // Disclosure arrow pinned to the icon's bottom-right corner; it
        // sits inside the same clickable rect built above, so clicking it
        // toggles the row's expanded state along with the rest of the icon.
        private static void DrawExpandArrow(Rect iconRect, bool isExpanded)
        {
            var arrowRect = new Rect(
                iconRect.xMax - ExpandArrowSize - 2,
                iconRect.yMax - ExpandArrowSize - 2,
                ExpandArrowSize, ExpandArrowSize);

            EditorGUI.LabelField(
                arrowRect,
                isExpanded ? "▼" : "▶",
                ExpandArrowStyle);
        }

        private void ToggleExpanded(string packageName)
        {
            if (!_expandedModules.Remove(packageName))
                _expandedModules.Add(packageName);
        }

        // Inlined module-details section shown below a row when its icon is
        // toggled open. Mirrors the layout the standalone module info popup
        // used to show, but wraps within the package list's own width and
        // scroll view instead of a fixed-size window.
        private static void DrawModuleDetails(
            GameLibModuleScanner.ModuleInfo module)
        {
            var manifest = module.Manifest;

            EditorGUILayout.Space(6);

            if (manifest == null)
            {
                EditorGUILayout.HelpBox(
                    "Module manifest is not available.", MessageType.Warning);
                return;
            }

            EditorGUILayout.LabelField(
                "Description", EditorStyles.boldLabel);

            EditorGUILayout.LabelField(
                string.IsNullOrEmpty(manifest.Description)
                    ? "(no description)"
                    : manifest.Description,
                EditorStyles.wordWrappedLabel);

            DrawDetailTags(manifest);
        }

        private static void DrawDetailTags(GameLibModuleManifest manifest)
        {
            if (manifest.Tags == null || manifest.Tags.Length == 0)
                return;

            EditorGUILayout.Space(10);

            EditorGUILayout.LabelField("Tags", EditorStyles.boldLabel);

            string hex = ColorUtility.ToHtmlStringRGB(TagColor);
            var builder = new StringBuilder();

            for (int i = 0; i < manifest.Tags.Length; i++)
            {
                if (i > 0)
                    builder.Append("   ");

                builder.Append("<color=#").Append(hex).Append('>');
                builder.Append('#').Append(manifest.Tags[i]);
                builder.Append("</color>");
            }

            EditorGUILayout.LabelField(builder.ToString(), RichTagsStyle);
        }

        private static GUIStyle RichMiniLabelStyle
        {
            get
            {
                if (_richMiniLabelStyle == null)
                {
                    _richMiniLabelStyle = new GUIStyle(EditorStyles.miniLabel)
                    {
                        richText = true
                    };
                }

                return _richMiniLabelStyle;
            }
        }

        private static GUIStyle RichTagsStyle
        {
            get
            {
                if (_richTagsStyle == null)
                {
                    _richTagsStyle = new GUIStyle(EditorStyles.miniLabel)
                    {
                        richText = true,
                        wordWrap = true
                    };
                }

                return _richTagsStyle;
            }
        }

        private static GUIStyle ExpandArrowStyle
        {
            get
            {
                if (_expandArrowStyle == null)
                {
                    _expandArrowStyle = new GUIStyle(EditorStyles.miniLabel)
                    {
                        alignment = TextAnchor.MiddleCenter
                    };

                    _expandArrowStyle.normal.textColor = StatusInactiveColor;
                }

                return _expandArrowStyle;
            }
        }

        private static GUIStyle StatusGreyStyle =>
            _statusGreyStyle ??= CreateStatusStyle(StatusInactiveColor);

        private static GUIStyle StatusGoodStyle =>
            _statusGoodStyle ??= CreateStatusStyle(StatusGoodColor);

        private static GUIStyle StatusBadStyle =>
            _statusBadStyle ??= CreateStatusStyle(StatusBadColor);

        private static GUIStyle CreateStatusStyle(Color color)
        {
            var style = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleRight
            };

            style.normal.textColor = color;
            return style;
        }

        private async void PullAll()
        {
            try
            {
                await PullLocalUPMPackages.PullAllAsync();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            if (this)
                Repaint();
        }

        private async void PullPackage(PackageInfo package)
        {
            try
            {
                await PullLocalUPMPackages.PullPackageAsync(package);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            if (this)
                Repaint();
        }

        private async void CheckAll()
        {
            GameLibModuleScanner.Scan();
            _ = PackageSourceSwitcher.RefreshKnownSourcesAsync();

            try
            {
                await PullLocalUPMPackages.CheckAllAsync();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            if (this)
                Repaint();
        }

        private async void CheckPackage(PackageInfo package)
        {
            try
            {
                await PullLocalUPMPackages.CheckPackageAsync(package);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }

            if (this)
                Repaint();
        }

        private async void SwitchToGit(PackageInfo package)
        {
            await RunSwitchAsync(new[] { package }, toGit: true);
        }

        private async void SwitchToLocal(PackageInfo package)
        {
            await RunSwitchAsync(new[] { package }, toGit: false);
        }

        private async void SwitchAllToGit()
        {
            await RunSwitchAsync(GetAllModulePackages(), toGit: true);
        }

        private async void SwitchAllToLocal()
        {
            await RunSwitchAsync(GetAllModulePackages(), toGit: false);
        }

        private async void UpdateGitModules()
        {
            try
            {
                var packages = PackageSourceSwitcher.GetGitPackages(
                    GetAllModulePackages());

                if (packages.Count == 0)
                {
                    EditorUtility.DisplayDialog(
                        "UPM Utils",
                        "No GameLib modules are installed from Git.",
                        "OK");
                    return;
                }

                var names = new StringBuilder();

                foreach (var package in packages)
                    names.AppendLine("- " + package.name);

                if (!EditorUtility.DisplayDialog(
                        "Update Git Modules",
                        $"Fetch the latest commit for {packages.Count} " +
                        $"module(s)?\n\n{names}",
                        "Update",
                        "Cancel"))
                    return;

                bool success =
                    await PackageSourceSwitcher.UpdateGitPackagesAsync(packages);

                RescanWhenIdle();

                if (!success)
                {
                    EditorUtility.DisplayDialog(
                        "UPM Utils",
                        "Update failed. See the Console for details.",
                        "OK");
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                if (this)
                    Repaint();
            }
        }

        private static IEnumerable<PackageInfo> GetAllModulePackages()
        {
            foreach (var module in GameLibModuleScanner.Modules)
                yield return module.Package;
        }

        private async Task RunSwitchAsync(
            IEnumerable<PackageInfo> packages, bool toGit)
        {
            try
            {
                await PackageSourceSwitcher.RefreshKnownSourcesAsync();

                var plan = PackageSourceSwitcher.BuildPlan(packages, toGit);

                if (plan.Eligible.Count == 0)
                {
                    EditorUtility.DisplayDialog(
                        "UPM Utils",
                        BuildIneligibleMessage(plan, toGit),
                        "OK");
                    return;
                }

                if (!await ConfirmSwitchAsync(plan, toGit))
                    return;

                bool success = await PackageSourceSwitcher.SwitchAsync(
                    plan.Eligible);

                // Package folders move and scripts recompile right after a
                // switch; touching the AssetDatabase now can crash the
                // editor, so rescan only once Unity is idle again.
                RescanWhenIdle();

                if (!success)
                {
                    EditorUtility.DisplayDialog(
                        "UPM Utils",
                        "Switch failed. See the Console for details.",
                        "OK");
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                if (this)
                    Repaint();
            }
        }

        private static void RescanWhenIdle()
        {
            EditorApplication.update -= RescanIfIdle;
            EditorApplication.update += RescanIfIdle;
        }

        private static void RescanIfIdle()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;

            EditorApplication.update -= RescanIfIdle;

            GameLibModuleScanner.Scan();
            _ = PackageSourceSwitcher.RefreshKnownSourcesAsync();

            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        private static async Task<bool> ConfirmSwitchAsync(
            PackageSourceSwitcher.SwitchPlan plan, bool toGit)
        {
            var warnings = new List<string>();
            bool includesSelf = false;

            foreach (var target in plan.Eligible)
            {
                if (PackageSourceSwitcher.IsSelfPackage(target.Package))
                    includesSelf = true;

                var status = await PackageSourceSwitcher.CheckStatusBeforeSwitchAsync(
                    target.Package, toGit);

                var problems = new List<string>(DescribeDirty(status));

                if (problems.Count > 0)
                {
                    warnings.Add(
                        $"{target.Package.name}: " +
                        string.Join(", ", problems));
                }
            }

            var message = new StringBuilder();

            message.AppendLine(
                toGit
                    ? $"Switch {plan.Eligible.Count} package(s) to Git."
                    : $"Switch {plan.Eligible.Count} package(s) to Local.");

            if (plan.Ineligible.Count > 0)
            {
                message.AppendLine();
                message.AppendLine(
                    $"Skipped {plan.Ineligible.Count} package(s):");

                foreach (var (package, reason) in plan.Ineligible)
                    message.AppendLine($"- {package.name}: {reason}");
            }

            if (warnings.Count > 0)
            {
                message.AppendLine();
                message.AppendLine(
                    "Warning - uncommitted, unsynced or unknown state:");

                foreach (var warning in warnings)
                    message.AppendLine("- " + warning);

                message.AppendLine();
                message.AppendLine(
                    "Nothing will be committed, pushed, pulled or " +
                    "discarded automatically.");
            }

            if (includesSelf)
            {
                message.AppendLine();
                message.AppendLine(
                    "This includes the GameLib package that hosts UPM " +
                    "Utils itself. Scripts may recompile and this " +
                    "window may close.");
            }

            return EditorUtility.DisplayDialog(
                "Confirm Package Source Switch",
                message.ToString(),
                "Switch",
                "Cancel");
        }

        private static IEnumerable<string> DescribeDirty(
            PullLocalUPMPackages.PackageGitStatus status)
        {
            if (status == null)
            {
                yield return "status could not be checked";
                yield break;
            }

            if (!string.IsNullOrEmpty(status.Error))
                yield return "Git error";
            else if (!string.IsNullOrEmpty(status.RemoteCheckError))
                yield return "fetch failed, push state unknown";
            else if (status.IsStandaloneRepository && !status.HasUpstream)
                yield return "no upstream, push state unknown";

            if (status.HasUncommittedChanges)
                yield return "uncommitted changes";

            if (status.HasUnpushedChanges)
                yield return "unpushed commits";

            if (status.HasUnpulledChanges)
                yield return "unpulled commits";
        }

        private static string BuildIneligibleMessage(
            PackageSourceSwitcher.SwitchPlan plan, bool toGit)
        {
            var message = new StringBuilder();

            message.AppendLine(
                toGit
                    ? "No packages can be switched to Git:"
                    : "No packages can be switched to Local:");

            foreach (var (package, reason) in plan.Ineligible)
                message.AppendLine($"- {package.name}: {reason}");

            return message.ToString();
        }
    }
}

#endif
