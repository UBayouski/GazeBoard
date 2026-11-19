using System.Collections.Generic;
using System.IO;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

namespace GazeBoard.EditorTools
{
    /// <summary>
    /// Removes Android permissions GazeBoard never uses from every Android build, so the store
    /// review (VRC.Quest.Security.2) sees only what the app needs.
    ///
    /// RECORD_AUDIO is injected by the Meta XR SDK's System Intelligence ASR manifest processor
    /// and by Unity when bundled code references the Microphone API; GazeBoard never records.
    /// USE_SCENE and USE_ANCHOR_API come from the Meta XR project config (scene/anchor support),
    /// which GazeBoard does not use either.
    ///
    /// Two layers: the entries are deleted from the generated unityLibrary manifest, and
    /// tools:node="remove" markers are added to the launcher manifest so the Gradle manifest
    /// merger also drops them if any library (AAR) declares them.
    /// </summary>
    public class StripUnusedPermissions : IPostGenerateGradleAndroidProject
    {
        private const string AndroidNs = "http://schemas.android.com/apk/res/android";
        private const string ToolsNs = "http://schemas.android.com/tools";

        public static readonly string[] Unused =
        {
            "android.permission.RECORD_AUDIO",
            "com.oculus.permission.USE_SCENE",
            "com.oculus.permission.USE_ANCHOR_API",
        };

        // After the Meta XR SDK's own manifest processors (the latest runs at 99999).
        public int callbackOrder => 200000;

        public void OnPostGenerateGradleAndroidProject(string unityLibraryPath)
        {
            string libManifest = Path.Combine(unityLibraryPath, "src", "main", "AndroidManifest.xml");
            string launcherManifest = Path.GetFullPath(Path.Combine(
                unityLibraryPath, "..", "launcher", "src", "main", "AndroidManifest.xml"));

            var removed = new List<string>();
            if (File.Exists(libManifest)) removed = StripFrom(libManifest);
            if (File.Exists(launcherManifest)) AddRemoveMarkers(launcherManifest);
            else Debug.LogWarning("[GazeBoard] Launcher manifest not found; permissions stripped from unityLibrary only.");

            Debug.Log("[GazeBoard] Unused permissions stripped: " +
                      (removed.Count > 0 ? string.Join(", ", removed) : "none present") +
                      "; remove markers added to the launcher manifest.");
        }

        private static List<string> StripFrom(string manifestPath)
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.Load(manifestPath);
            var removed = new List<string>();
            var unused = new HashSet<string>(Unused);
            var nodes = doc.GetElementsByTagName("uses-permission");
            for (int i = nodes.Count - 1; i >= 0; i--)
            {
                var el = (XmlElement)nodes[i];
                string name = el.GetAttribute("name", AndroidNs);
                if (!unused.Contains(name)) continue;
                el.ParentNode.RemoveChild(el);
                removed.Add(name);
            }
            doc.Save(manifestPath);
            return removed;
        }

        private static void AddRemoveMarkers(string manifestPath)
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.Load(manifestPath);
            XmlElement root = doc.DocumentElement;
            if (root == null) return;
            if (!root.HasAttribute("xmlns:tools")) root.SetAttribute("xmlns:tools", ToolsNs);

            var present = new HashSet<string>();
            foreach (XmlElement el in root.GetElementsByTagName("uses-permission"))
                present.Add(el.GetAttribute("name", AndroidNs));

            foreach (string perm in Unused)
            {
                if (present.Contains(perm)) continue;
                XmlElement el = doc.CreateElement("uses-permission");
                el.SetAttribute("name", AndroidNs, perm);
                el.SetAttribute("node", ToolsNs, "remove");
                root.AppendChild(el);
            }
            doc.Save(manifestPath);
        }
    }
}
