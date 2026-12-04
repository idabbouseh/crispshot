// Renders packaging/AppxManifest.template.xml for the Microsoft Store package (PLAN 11.3).
// One source for two users: tools/make-msix.ps1 loads this file with Add-Type on the Windows
// runner, and tests/CrispShot.Core.Tests compiles it for the unit tests. Not part of the app.
// Keep it to plain C# that PowerShell's Add-Type compiles (no file-scoped namespace, no records).
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace CrispShot.Packaging
{
    public static class AppxManifestRenderer
    {
        public const string FoundationNs = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        public const string UapNs = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
        public const string Uap3Ns = "http://schemas.microsoft.com/appx/manifest/uap/windows10/3";
        public const string DesktopNs = "http://schemas.microsoft.com/appx/manifest/desktop/windows10";
        public const string RescapNs = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";
        public const string StartupTaskId = "CrispShotStartup";
        public const string Alias = "crispshot.exe";

        private static readonly Regex NamePattern = new Regex(@"^[-.A-Za-z0-9]{3,50}$");
        private static readonly Regex VersionPattern = new Regex(@"^(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:[-+].*)?$");

        /// <summary>The package version for an app version: major.minor.build.0 (the Store requires
        /// the fourth part to be 0). A pre-release or build suffix is dropped.</summary>
        public static string PackageVersion(string appVersion)
        {
            var m = VersionPattern.Match((appVersion ?? "").Trim());
            if (!m.Success) throw new ArgumentException("Not a usable version: '" + appVersion + "'.");
            var parts = new[] { m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Success ? m.Groups[3].Value : "0" };
            foreach (var p in parts)
            {
                int n;
                if (!int.TryParse(p, out n) || n > 65535) throw new ArgumentException("Version part out of range (0-65535): '" + appVersion + "'.");
            }
            return string.Join(".", parts.Select(p => int.Parse(p).ToString())) + ".0";
        }

        /// <summary>True for the committed placeholder identity (not yet copied from Partner Center).</summary>
        public static bool IsPlaceholder(string name, string publisher) =>
            (name ?? "").IndexOf("PLACEHOLDER", StringComparison.OrdinalIgnoreCase) >= 0 ||
            (publisher ?? "").Trim() == "CN=00000000-0000-0000-0000-000000000000";

        /// <summary>Null when <paramref name="name"/> and <paramref name="publisher"/> can be a package
        /// identity, otherwise what is wrong (make-msix.ps1 checks workflow inputs with it).</summary>
        public static string IdentityProblem(string name, string publisher)
        {
            name = (name ?? "").Trim();
            publisher = (publisher ?? "").Trim();
            if (!NamePattern.IsMatch(name))
                return "Package name must be 3 to 50 letters, digits, '.' or '-': '" + name + "'.";
            if (!publisher.StartsWith("CN=", StringComparison.Ordinal))
                return "Publisher must be the distinguished name from Partner Center, starting with CN=: '" + publisher + "'.";
            return null;
        }

        /// <summary>Fills in the template and checks the result (see <see cref="Validate"/>).
        /// <paramref name="displayName"/> is the product name reserved in Partner Center; the Store
        /// rejects a package whose DisplayName differs from it.</summary>
        public static string Render(string template, string name, string publisher, string publisherDisplayName, string displayName, string appVersion)
        {
            if (template == null) throw new ArgumentNullException("template");
            name = (name ?? "").Trim();
            publisher = (publisher ?? "").Trim();
            publisherDisplayName = (publisherDisplayName ?? "").Trim();
            displayName = (displayName ?? "").Trim();
            string problem = IdentityProblem(name, publisher);
            if (problem != null) throw new ArgumentException(problem);
            if (publisherDisplayName.Length == 0) throw new ArgumentException("Publisher display name is empty.");
            if (displayName.Length == 0 || displayName.Length > 256) throw new ArgumentException("Display name must be 1 to 256 characters: '" + displayName + "'.");

            string xml = template
                .Replace("{{IdentityName}}", Escape(name))
                .Replace("{{Publisher}}", Escape(publisher))
                .Replace("{{PublisherDisplayName}}", Escape(publisherDisplayName))
                .Replace("{{DisplayName}}", Escape(displayName))
                .Replace("{{Version}}", PackageVersion(appVersion));
            var left = Regex.Match(xml, @"\{\{\w+\}\}");
            if (left.Success) throw new ArgumentException("The template has an unknown placeholder " + left.Value + ".");
            var problems = Validate(xml);
            if (problems.Count > 0) throw new ArgumentException("The rendered manifest is not valid: " + string.Join("; ", problems));
            return xml;
        }

        /// <summary>The checks the Store package depends on; an empty list means the manifest is fine.</summary>
        public static IList<string> Validate(string xml)
        {
            var problems = new List<string>();
            var doc = new XmlDocument();
            try
            {
                doc.LoadXml(xml);
            }
            catch (XmlException ex)
            {
                problems.Add("not well-formed XML: " + ex.Message);
                return problems;
            }
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("f", FoundationNs);
            ns.AddNamespace("uap", UapNs);
            ns.AddNamespace("uap3", Uap3Ns);
            ns.AddNamespace("desktop", DesktopNs);
            ns.AddNamespace("rescap", RescapNs);

            var identity = doc.SelectSingleNode("/f:Package/f:Identity", ns) as XmlElement;
            if (identity == null) problems.Add("no Identity");
            else
            {
                string version = identity.GetAttribute("Version");
                if (!Regex.IsMatch(version, @"^\d+\.\d+\.\d+\.0$")) problems.Add("Identity Version must be major.minor.build.0, not '" + version + "'");
                if (!identity.GetAttribute("Publisher").StartsWith("CN=", StringComparison.Ordinal)) problems.Add("Identity Publisher must start with CN=");
                if (!NamePattern.IsMatch(identity.GetAttribute("Name"))) problems.Add("Identity Name is not valid");
            }

            var displayName = doc.SelectSingleNode("/f:Package/f:Properties/f:DisplayName", ns);
            var visual = doc.SelectSingleNode("/f:Package/f:Applications/f:Application/uap:VisualElements", ns) as XmlElement;
            if (displayName == null || displayName.InnerText.Trim().Length == 0) problems.Add("no Properties/DisplayName");
            else if (visual == null || visual.GetAttribute("DisplayName") != displayName.InnerText)
                problems.Add("uap:VisualElements DisplayName must equal Properties/DisplayName (the reserved product name)");

            var capabilities = doc.SelectSingleNode("/f:Package/f:Capabilities", ns);
            var caps = capabilities == null ? new List<XmlElement>() : capabilities.ChildNodes.OfType<XmlElement>().ToList();
            if (caps.Count != 1 || caps[0].LocalName != "Capability" || caps[0].NamespaceURI != RescapNs || caps[0].GetAttribute("Name") != "runFullTrust")
                problems.Add("the only capability must be rescap:runFullTrust (found: " +
                             (caps.Count == 0 ? "none" : string.Join(", ", caps.Select(c => c.Name + " " + c.GetAttribute("Name")))) + ")");

            var apps = doc.SelectNodes("/f:Package/f:Applications/f:Application", ns);
            if (apps == null || apps.Count != 1) problems.Add("exactly one Application is expected");
            else
            {
                var app = (XmlElement)apps[0];
                if (app.GetAttribute("EntryPoint") != "Windows.FullTrustApplication") problems.Add("Application EntryPoint must be Windows.FullTrustApplication");
                if (app.GetAttribute("Executable") != "CrispShot.exe") problems.Add("Application Executable must be CrispShot.exe");
                var task = app.SelectSingleNode("f:Extensions/desktop:Extension[@Category='windows.startupTask']/desktop:StartupTask", ns) as XmlElement;
                if (task == null) problems.Add("no desktop:StartupTask");
                else if (task.GetAttribute("TaskId") != StartupTaskId || task.GetAttribute("Enabled") != "false")
                    problems.Add("the StartupTask must have TaskId " + StartupTaskId + " and Enabled=\"false\"");
                var alias = app.SelectSingleNode("f:Extensions/uap3:Extension[@Category='windows.appExecutionAlias']/uap3:AppExecutionAlias/desktop:ExecutionAlias", ns) as XmlElement;
                if (alias == null || alias.GetAttribute("Alias") != Alias) problems.Add("no app execution alias " + Alias);
            }

            var family = doc.SelectSingleNode("/f:Package/f:Dependencies/f:TargetDeviceFamily", ns) as XmlElement;
            if (family == null || family.GetAttribute("Name") != "Windows.Desktop" || family.GetAttribute("MinVersion") != "10.0.17763.0")
                problems.Add("TargetDeviceFamily must be Windows.Desktop with MinVersion 10.0.17763.0");
            return problems;
        }

        private static string Escape(string value) =>
            value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
    }
}
