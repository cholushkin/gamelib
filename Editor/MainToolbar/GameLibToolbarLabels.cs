using System.IO;
using UnityEngine;

namespace GameLib.Editor
{
    public static class GameLibToolbarLabels
    {
        [ToolbarLabel]
        public static string VersionAndBranch() => $"{Application.version} ({GetGitBranch()})";

        private static string GetGitBranch()
        {
            var dir = new DirectoryInfo(Application.dataPath);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, ".git")) && !Directory.Exists(Path.Combine(dir.FullName, ".git")))
                dir = dir.Parent;
            if (dir == null)
                return "no git";

            var gitPath = Path.Combine(dir.FullName, ".git");
            if (File.Exists(gitPath))
                gitPath = Path.GetFullPath(Path.Combine(dir.FullName, File.ReadAllText(gitPath).Trim().Substring("gitdir:".Length).Trim()));

            var head = File.ReadAllText(Path.Combine(gitPath, "HEAD")).Trim();
            const string refPrefix = "ref: refs/heads/";
            return head.StartsWith(refPrefix) ? head.Substring(refPrefix.Length) : head.Substring(0, 7);
        }
    }
}
