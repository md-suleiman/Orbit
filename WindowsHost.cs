using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace CodexSwitcher {
    // Windows-only adapter. Construction does not read authentication or mutate files.
    public sealed class WindowsHost : IHost {
        private const int AuthLimit = 1024 * 1024;
        private const int VaultLimit = 32 * 1024 * 1024;
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CodexSwitcher.LocalVault.v1.Windows.CurrentUser");
        private readonly string authPath;
        private readonly string vaultDirectory;
        private readonly string vaultPath;

        private AppInstall lastInstall;
#if TEST_BUILD
        private readonly bool syntheticFixture;
#endif

        private const string DiscoveryScript =
            "$ErrorActionPreference='Stop';" +
            "[Console]::OutputEncoding=[System.Text.UTF8Encoding]::new($false);" +
            "$apps=@(Get-AppxPackage -Name 'OpenAI.Codex' -ErrorAction Stop);" +
            "if($apps.Count -ne 1 -or $apps[0].PackageFamilyName -ne 'OpenAI.Codex_2p2nqsd0c76g0'){throw 'PACKAGE_SELECTION'};" +
            "$manifest=Get-AppxPackageManifest -Package $apps[0].PackageFullName;" +
            "$entry=@($manifest.SelectNodes('//*[local-name()=''Application'']')|Where-Object {[IO.Path]::GetFileName($_.GetAttribute('Executable')) -eq 'ChatGPT.exe'});" +
            "if($entry.Count -ne 1){throw 'APP_ENTRY'};" +
            "$runtimes=@(Get-AppxPackage -Name 'OpenAI.CodexPrimaryRuntime*' -ErrorAction Stop);" +
            "[pscustomobject]@{version=$apps[0].Version.ToString();" +
            "desktopRoot=$apps[0].InstallLocation;appId=$entry[0].GetAttribute('Id');" +
            "runtimeRoots=@($runtimes|ForEach-Object {$_.InstallLocation})}" +
            "|ConvertTo-Json -Depth 4 -Compress";

        public WindowsHost() {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            authPath = Path.Combine(profile, ".codex", "auth.json");
            vaultDirectory = Path.Combine(local, "CodexSwitcher");
            vaultPath = Path.Combine(vaultDirectory, "vault.bin");

        }

#if TEST_BUILD
        // Compiled into the test executable only. The production companion has no
        // alternate-state constructor and cannot bypass its process checks.
        internal WindowsHost(string fixtureRoot) {
            RequireWindows();
            RequireDirectory(fixtureRoot);
            string root = Path.GetFullPath(fixtureRoot);
            IdentityReference owner = Directory.GetAccessControl(root, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
            if (!CurrentUser().Equals(owner)) throw new UserError("The synthetic fixture must belong to the current Windows user.");
            authPath = Path.Combine(root, "fixture-auth.json");
            vaultDirectory = Path.Combine(root, "vault");
            vaultPath = Path.Combine(vaultDirectory, "vault.bin");
            string aliasPath = Path.Combine(root, "never-launched.exe");
            lastInstall = new AppInstall { Version = "0.0.0.0", AliasPath = aliasPath, PackageRoots = new List<string> { root } };
            syntheticFixture = true;
        }
#endif

        public AppInstall DetectApp() {
            try {
                RequireSupportedEnvironment();
#if TEST_BUILD
                if (syntheticFixture) return CopyInstall(lastInstall);
#endif
                string text = DiscoverPackageJson();
                JavaScriptSerializer json = new JavaScriptSerializer();
                json.MaxJsonLength = 128 * 1024;
                json.RecursionLimit = 12;
                Dictionary<string, object> value = json.DeserializeObject(text) as Dictionary<string, object>;
                if (value == null) throw new UserError("Windows did not return a usable ChatGPT installation record.");
                AppInstall app = new AppInstall();
                app.Version = StringValue(value, "version");
                Version parsed;
                if (!Version.TryParse(app.Version, out parsed))
                    throw new UserError("Windows did not return a usable ChatGPT version.");
                AddPackageRoot(app, StringValue(value, "desktopRoot"));
                object rawRoots;
                if (value.TryGetValue("runtimeRoots", out rawRoots)) {
                    object[] roots = rawRoots as object[];
                    if (roots == null) throw new UserError("Windows did not return usable runtime package locations.");
                    foreach (object root in roots) {
                        string path = root as string;
                        if (String.IsNullOrEmpty(path)) throw new UserError("A Codex runtime package has no installation location.");
                        AddPackageRoot(app, path);
                    }
                }
                string id=StringValue(value,"appId");
                if (!System.Text.RegularExpressions.Regex.IsMatch(id,@"\A[A-Za-z0-9.-]{1,128}\z"))
                    throw new UserError("The registered ChatGPT app entry is unavailable. Open ChatGPT from Start and retry.");
                app.AliasPath = @"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!"+id;
                lastInstall = CopyInstall(app);
                return app;
            } catch (UserError) { throw; }
            catch { throw new UserError("Could not inspect the installed ChatGPT desktop package. No login files were changed."); }
        }

        public void RequireIdle(AppInstall app) {
            try {
                RequireSupportedEnvironment();
#if TEST_BUILD
                if (syntheticFixture) return;
#endif
                if (app == null || app.PackageRoots == null || app.PackageRoots.Count == 0)
                    throw new UserError("Detect the ChatGPT installation before switching.");
                List<string> roots = new List<string>();
                foreach (string root in app.PackageRoots) roots.Add(Path.GetFullPath(root).TrimEnd('\\') + "\\");
                HashSet<string> named = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                    "ChatGPT", "chatgpt-desktop", "codex", "codex-app-server",
                    "Code", "Code-Insiders", "Code - Insiders", "Cursor", "Windsurf"
                };
                SortedSet<string> busy = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Process process in Process.GetProcesses()) {
                    using (process) {
                        string name;
                        try { name = process.ProcessName; }
                        catch { continue; } // Protected unrelated system processes may have no accessible metadata.
                        bool relevantName = named.Contains(name);
                        string executable;
                        if (!TryGetProcessPath(process.Id, out executable)) {
                            if (relevantName) {
                                bool exited = false;
                                try { exited = process.HasExited; } catch { }
                                if (!exited) throw new UserError("A running ChatGPT, Codex, or editor process could not be inspected. Close those applications and retry.");
                            }
                            continue;
                        }
                        bool packageProcess = false;
                        string full = Path.GetFullPath(executable);
                        foreach (string root in roots) {
                            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { packageProcess = true; break; }
                        }
                        if (relevantName || packageProcess) busy.Add(SafeProcessName(name));
                    }
                }
                if (busy.Count != 0)
                    throw new UserError("Close these applications before saving or switching a login: " + String.Join(", ", busy) + ". Finish work and quit the apps from their tray icons. If extension-host remains, close the browser using the Codex extension.");
            } catch (UserError) { throw; }
            catch { throw new UserError("Could not confirm that ChatGPT and local Codex processes are closed. Close them and retry."); }
        }

        public byte[] ReadAuth() {
            try {
                RequireSupportedEnvironment();
                return ReadBoundedFile(authPath, AuthLimit);
            } catch (UserError) { throw; }
            catch { throw new UserError("Could not read the local Codex authentication file. Close ChatGPT and other Codex clients, then retry."); }
        }

        public void ReplaceAuth(byte[] expectedCurrent, byte[] replacement) {
            string stagePath = null;
            FileIdentity stageIdentity = null;
            FileStream guard = null;
            byte[] observed = null;
            bool cleanupOk = true;
            UserError failure = null;
            try {
                RequireSupportedEnvironment();
                if (replacement == null || replacement.Length == 0 || replacement.Length > AuthLimit)
                    throw new UserError("The saved login cannot be written because its size is invalid.");
                if (expectedCurrent != null && expectedCurrent.Length > AuthLimit)
                    throw new UserError("The current login is larger than this switcher supports.");
                AppInstall app = lastInstall ?? DetectApp();
                RequireIdle(app);
                RequireDirectory(Path.GetDirectoryName(authPath));
                FileAttributes? attributes = CheckLocalPath(authPath, false);
                FileIdentity originalIdentity = null;
                if (attributes.HasValue) {
                    RequireRegularFile(attributes.Value);
                    // Read and delete sharing permits File.Replace while denying in-place writers.
                    guard = new FileStream(authPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    originalIdentity = IdentityOf(guard);
                    observed = ReadStream(guard, AuthLimit);
                    if (!SameBytes(observed, expectedCurrent)) throw ChangedAuth();
                } else {
                    if (expectedCurrent != null) throw ChangedAuth();
                }

                stagePath = Path.Combine(Path.GetDirectoryName(authPath), ".codex-switcher-" + Guid.NewGuid().ToString("N") + ".tmp");
                CheckLocalPath(stagePath, false);
                // Keep plaintext staging private even when the canonical auth
                // file has broader inherited permissions. File.Replace preserves
                // the canonical file's ACL and fails on metadata-merge errors.
                using (FileStream stage = CreateStage(stagePath, PrivateFileSecurity())) {
                    stageIdentity = IdentityOf(stage);
                    stage.Write(replacement, 0, replacement.Length);
                    stage.Flush(true);
                }
                RequireIdle(app);
                FileAttributes? finalAttributes = CheckLocalPath(authPath, false);
                if (expectedCurrent == null) {
                    if (finalAttributes.HasValue) throw ChangedAuth();
                    // Move never overwrites a file that appeared after the absence check.
                    File.Move(stagePath, authPath);
                } else {
                    if (!finalAttributes.HasValue) throw ChangedAuth();
                    RequireRegularFile(finalAttributes.Value);
                    using (FileStream latest = new FileStream(authPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) {
                        byte[] latestBytes = null;
                        try {
                            if (!originalIdentity.Equals(IdentityOf(latest))) throw ChangedAuth();
                            latestBytes = ReadStream(latest, AuthLimit);
                            if (!SameBytes(latestBytes, expectedCurrent)) throw ChangedAuth();
                            // No plaintext backup; metadata/ACL merge errors are never ignored.
                            File.Replace(stagePath, authPath, null);
                        } finally { Clear(latestBytes); }
                    }
                }
                if (guard != null) { guard.Dispose(); guard = null; }
                byte[] result = null;
                try {
                    result = ReadBoundedFile(authPath, AuthLimit);
                    if (!SameBytes(result, replacement))
                        throw new UserError("The authentication file changed during switching. Keep the saved recovery login and check the account before continuing.");
                } finally { Clear(result); }
            } catch (UserError ex) { failure = ex; }
            catch { failure = new UserError("Windows could not complete the authentication-file replacement. Keep the encrypted recovery login and use Restore previous login after closing ChatGPT."); }
            finally {
                if (guard != null) guard.Dispose();
                Clear(observed);
                if (stagePath != null && stageIdentity != null) cleanupOk = CleanupOwnStage(stagePath, stageIdentity);
            }
            if (!cleanupOk)
                throw new UserError("The switch did not finish cleanly: its temporary authentication file could not be safely removed. Close ChatGPT and keep the encrypted recovery login. The temporary file is inside the Codex home directory.");
            if (failure != null) throw failure;
        }

        public byte[] LoadVault() {
            try {
                RequireSupportedEnvironment();
                return ReadBoundedFile(vaultPath, VaultLimit);
            } catch (UserError) { throw; }
            catch { throw new UserError("Could not read the local encrypted switcher vault."); }
        }

        public void SaveVault(byte[] encrypted) {
            string stagePath = null;
            FileIdentity stageIdentity = null;
            try {
                RequireSupportedEnvironment();
                if (encrypted == null || encrypted.Length == 0 || encrypted.Length > VaultLimit)
                    throw new UserError("The encrypted vault size is invalid.");
                // Reject accidentally supplied plaintext before anything is saved to disk.
                byte[] verification = null;
                try { verification = Unprotect(encrypted); }
                finally { Clear(verification); }
                EnsurePrivateVaultDirectory();
                FileAttributes? existing = CheckLocalPath(vaultPath, false);
                if (existing.HasValue) {
                    RequireRegularFile(existing.Value);
                    RequireOwnedFile(vaultPath);
                    File.SetAccessControl(vaultPath, PrivateFileSecurity());
                }
                stagePath = Path.Combine(vaultDirectory, ".vault-" + Guid.NewGuid().ToString("N") + ".tmp");
                CheckLocalPath(stagePath, false);
                using (FileStream stage = CreateStage(stagePath, PrivateFileSecurity())) {
                    stageIdentity = IdentityOf(stage);
                    stage.Write(encrypted, 0, encrypted.Length);
                    stage.Flush(true);
                }
                FileAttributes? beforeCommit = CheckLocalPath(vaultPath, false);
                if (existing.HasValue) {
                    if (!beforeCommit.HasValue) throw new UserError("The encrypted vault changed during saving. Restart the switcher before continuing.");
                    RequireRegularFile(beforeCommit.Value);
                    File.Replace(stagePath, vaultPath, null);
                } else {
                    if (beforeCommit.HasValue) throw new UserError("An encrypted vault appeared during saving. Restart the switcher before continuing.");
                    File.Move(stagePath, vaultPath);
                }
            } catch (UserError) { throw; }
            catch { throw new UserError("Windows could not safely save the encrypted vault. Restart the switcher before changing logins."); }
            finally {
                if (stagePath != null && stageIdentity != null) CleanupOwnStage(stagePath, stageIdentity);
            }
        }

        public byte[] Protect(byte[] plain) {
            try {
                RequireWindows();
                if (plain == null || plain.Length > VaultLimit) throw new UserError("The vault data size is invalid.");
                return ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
            } catch (UserError) { throw; }
            catch { throw new UserError("Windows could not encrypt this login for the current Windows user."); }
        }

        public byte[] Unprotect(byte[] encrypted) {
            try {
                RequireWindows();
                if (encrypted == null || encrypted.Length == 0 || encrypted.Length > VaultLimit)
                    throw new UserError("The encrypted vault size is invalid.");
                return ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            } catch (UserError) { throw; }
            catch { throw new UserError("Windows could not unlock this vault. Use the Windows account that saved it, and keep the original vault file."); }
        }

        public void OpenApp(AppInstall app) {
            try {
                RequireSupportedEnvironment();
#if TEST_BUILD
                if (syntheticFixture) throw new UserError("Synthetic tests cannot launch the real desktop application.");
#endif
                if (app == null || lastInstall == null || !String.Equals(app.AliasPath,lastInstall.AliasPath,StringComparison.Ordinal) ||
                    !app.AliasPath.StartsWith(@"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!",StringComparison.Ordinal))
                    throw new UserError("The registered ChatGPT app entry could not be verified.");
                string explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                using(Process launched=Process.Start(new ProcessStartInfo(explorer,app.AliasPath){UseShellExecute=false})){}
            } catch (UserError) { throw; }
            catch { throw new UserError("Could not open ChatGPT. Open it from the Windows Start menu and check its account and workspace."); }
        }

        public void OpenLink(string uri) {
            try {
                RequireSupportedEnvironment();
#if TEST_BUILD
                if (syntheticFixture) throw new UserError("Synthetic tests cannot open real application links.");
#endif
                Uri parsed;
                if (String.IsNullOrEmpty(uri) || uri.Length > 24000 || !Uri.TryCreate(uri, UriKind.Absolute, out parsed) ||
                    !String.Equals(parsed.Scheme, "codex", StringComparison.OrdinalIgnoreCase) ||
                    !String.IsNullOrEmpty(parsed.UserInfo) || parsed.Port != -1 || !String.IsNullOrEmpty(parsed.Fragment) ||
                    !(String.Equals(parsed.Host, "threads", StringComparison.OrdinalIgnoreCase) || String.Equals(parsed.Host, "new", StringComparison.OrdinalIgnoreCase)))
                    throw new UserError("Only a supported local Codex thread or project link can be opened.");
                foreach (char c in uri) if (Char.IsControl(c)) throw new UserError("The Codex link contains invalid characters.");
                Process.Start(new ProcessStartInfo { FileName = parsed.AbsoluteUri, UseShellExecute = true });
            } catch (UserError) { throw; }
            catch { throw new UserError("Could not open this local Codex link. Open the project in ChatGPT directly."); }
        }

        private static string DiscoverPackageJson() {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string system = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32";
            string powershell = Path.Combine(windows, system, "WindowsPowerShell", "v1.0", "powershell.exe");
            ProcessStartInfo start = new ProcessStartInfo();
            start.FileName = powershell;
            start.Arguments = "-NoLogo -NoProfile -NonInteractive -Command \"" + DiscoveryScript + "\"";
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.StandardOutputEncoding = new UTF8Encoding(false, true);
            // Limit module discovery to the Windows installation, without changing the user's environment.
            start.EnvironmentVariables["PSModulePath"] = Path.Combine(windows, "System32", "WindowsPowerShell", "v1.0", "Modules");
            using (Process process = new Process()) {
                process.StartInfo = start;
                if (!process.Start()) throw new UserError("Could not start Windows package discovery.");
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(15000)) {
                    // Only our own read-only discovery child is stopped, never ChatGPT or its tasks.
                    try { process.Kill(); process.WaitForExit(1000); } catch { }
                    throw new UserError("Windows package discovery took too long. Retry after Windows finishes installing or updating applications.");
                }
                if (!Task.WaitAll(new Task[] { output, error }, 2000) || process.ExitCode != 0)
                    throw new UserError("Windows could not find one registered OpenAI.Codex desktop package for this user.");
                string result = output.Result;
                if (result.Length > 128 * 1024) throw new UserError("Windows returned an unexpected package-discovery response.");
                return result.Trim();
            }
        }

        private static void RequireSupportedEnvironment() {
            RequireWindows();
            string[] names = { "CODEX_HOME", "CODEX_SQLITE_HOME" };
            EnvironmentVariableTarget[] scopes = { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine };
            foreach (string name in names) foreach (EnvironmentVariableTarget scope in scopes) {
                if (!String.IsNullOrEmpty(Environment.GetEnvironmentVariable(name, scope)))
                    throw new UserError("Switch mode supports the default Codex state locations only. A CODEX_HOME or CODEX_SQLITE_HOME override is configured; no environment settings were changed.");
            }
        }

        private static void RequireWindows() {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                throw new UserError("Orbit requires Windows and the current user's Windows credential protection.");
        }

        // Returns null only for a missing path. Access-denied errors are never treated as absence.
        private static FileAttributes? CheckLocalPath(string path, bool allowFinalReparse) {
            if (String.IsNullOrEmpty(path) || !Path.IsPathRooted(path))
                throw new UserError("An absolute local path is required for switcher state and installation files.");
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full);
            if (String.IsNullOrEmpty(root) || root.Length != 3 || !Char.IsLetter(root[0]) || root[1] != ':' || root[2] != '\\' ||
                full.Substring(2).IndexOf(':') >= 0 || new DriveInfo(root).DriveType != DriveType.Fixed)
                throw new UserError("Switcher state and installation paths must be on local fixed drives.");
            string[] parts = full.Substring(root.Length).Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            string current = root;
            FileAttributes? result = null;
            for (int index = -1; index < parts.Length; index++) {
                if (index >= 0) current = Path.Combine(current, parts[index]);
                FileAttributes attributes;
                try { attributes = File.GetAttributes(current); }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
                bool final = index == parts.Length - 1;
                if ((attributes & FileAttributes.ReparsePoint) != 0 && !(final && allowFinalReparse))
                    throw new UserError("A state or installation path uses a link or junction. Switch mode will not follow it.");
                if (!final && (attributes & FileAttributes.Directory) == 0)
                    throw new UserError("A required directory path is not a directory.");
                result = attributes;
            }
            return result;
        }

        private static void RequireDirectory(string path) {
            FileAttributes? value = CheckLocalPath(path, false);
            if (!value.HasValue || (value.Value & FileAttributes.Directory) == 0)
                throw new UserError("A required local directory is unavailable. Switch mode does not move or recreate Codex state.");
        }

        private static void RequireRegularFile(FileAttributes value) {
            if ((value & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new UserError("The expected local state file is not a regular file.");
        }

        private static byte[] ReadBoundedFile(string path, int limit) {
            FileAttributes? attributes = CheckLocalPath(path, false);
            if (!attributes.HasValue) return null;
            RequireRegularFile(attributes.Value);
            try {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    IdentityOf(stream);
                    return ReadStream(stream, limit);
                }
            } catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        private static byte[] ReadStream(FileStream stream, int limit) {
            long length = stream.Length;
            if (length > limit || length < 0) throw new UserError("A local state file is larger than this switcher supports.");
            byte[] bytes = new byte[(int)length];
            try {
                int offset = 0;
                while (offset < bytes.Length) {
                    int count = stream.Read(bytes, offset, bytes.Length - offset);
                    if (count == 0) throw new UserError("A local state file changed while it was being read. Retry after closing Codex.");
                    offset += count;
                }
                if (stream.ReadByte() != -1) throw new UserError("A local state file changed while it was being read. Retry after closing Codex.");
                return bytes;
            } catch { Clear(bytes); throw; }
        }

        private static FileStream CreateStage(string path, FileSecurity security) {
            return new FileStream(path, FileMode.CreateNew,
                FileSystemRights.Write | FileSystemRights.ReadAttributes | FileSystemRights.Delete,
                FileShare.None, 4096, FileOptions.WriteThrough, security);
        }

        private static SecurityIdentifier CurrentUser() {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) {
                if (identity.User == null) throw new UserError("Windows could not identify the current user for private storage.");
                return identity.User;
            }
        }

        private static FileSecurity PrivateFileSecurity() {
            SecurityIdentifier owner = CurrentUser();
            FileSecurity security = new FileSecurity();
            security.SetOwner(owner);
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl, AccessControlType.Allow));
            return security;
        }

        private void EnsurePrivateVaultDirectory() {
            RequireDirectory(Path.GetDirectoryName(vaultDirectory));
            FileAttributes? existing = CheckLocalPath(vaultDirectory, false);
            SecurityIdentifier owner = CurrentUser();
            DirectorySecurity security = new DirectorySecurity();
            security.SetOwner(owner);
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            if (existing.HasValue) {
                if ((existing.Value & FileAttributes.Directory) == 0) throw new UserError("The switcher's private storage location is not a directory.");
                IdentityReference storedOwner = Directory.GetAccessControl(vaultDirectory, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
                if (!owner.Equals(storedOwner)) throw new UserError("The switcher's storage directory is not owned by the current Windows user.");
                Directory.SetAccessControl(vaultDirectory, security);
            } else Directory.CreateDirectory(vaultDirectory, security);
            RequireDirectory(vaultDirectory);
        }

        private static void RequireOwnedFile(string path) {
            using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                IdentityOf(file); // Reject a linked replacement before changing this app-owned file's ACL.
                IdentityReference owner = file.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
                if (!CurrentUser().Equals(owner)) throw new UserError("The switcher's encrypted vault is not owned by the current Windows user.");
            }
        }

        private static bool SameBytes(byte[] left, byte[] right) {
            if (left == null || right == null) return left == null && right == null;
            if (left.Length != right.Length) return false;
            int different = 0;
            for (int index = 0; index < left.Length; index++) different |= left[index] ^ right[index];
            return different == 0;
        }

        private static void Clear(byte[] bytes) { if (bytes != null) Array.Clear(bytes, 0, bytes.Length); }
        private static UserError ChangedAuth() { return new UserError("The current login changed since it was checked. Nothing was deliberately overwritten; refresh the switcher before continuing."); }
        private static string StringValue(Dictionary<string, object> map, string name) {
            object value;
            if (!map.TryGetValue(name, out value) || !(value is string) || String.IsNullOrWhiteSpace((string)value))
                throw new UserError("Windows returned incomplete application metadata.");
            return (string)value;
        }
        private static string SafeProcessName(string name) {
            StringBuilder safe = new StringBuilder();
            foreach (char c in name) if (!Char.IsControl(c) && safe.Length < 64) safe.Append(c);
            return safe.Length == 0 ? "a Codex component" : safe.ToString();
        }
        private static void AddPackageRoot(AppInstall app, string path) {
            RequireDirectory(path);
            string root = Path.GetFullPath(path).TrimEnd('\\');
            foreach (string existing in app.PackageRoots) if (String.Equals(root, existing, StringComparison.OrdinalIgnoreCase)) return;
            app.PackageRoots.Add(root);
        }
        private static AppInstall CopyInstall(AppInstall app) {
            return new AppInstall { Version = app.Version, AliasPath = app.AliasPath, PackageRoots = new List<string>(app.PackageRoots) };
        }

        private sealed class FileIdentity {
            internal uint Volume;
            internal uint High;
            internal uint Low;
            public override bool Equals(object other) {
                FileIdentity value = other as FileIdentity;
                return value != null && Volume == value.Volume && High == value.High && Low == value.Low;
            }
            public override int GetHashCode() { return (int)(Volume ^ High ^ Low); }
        }

        private static FileIdentity IdentityOf(FileStream stream) {
            ByHandleFileInformation info;
            if (!GetFileInformationByHandle(stream.SafeFileHandle, out info))
                throw new UserError("Windows could not verify a local file handle.");
            if ((info.Attributes & (uint)(FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new UserError("The local file handle is not a regular file.");
            if (info.NumberOfLinks != 1)
                throw new UserError("A local state file has multiple hard links. Switch mode will not switch or replace it.");
            return new FileIdentity { Volume = info.VolumeSerialNumber, High = info.FileIndexHigh, Low = info.FileIndexLow };
        }

        private static bool CleanupOwnStage(string path, FileIdentity expected) {
            try {
                FileAttributes? attributes = CheckLocalPath(path, false);
                if (!attributes.HasValue) return true;
                RequireRegularFile(attributes.Value);
                using (FileStream file = new FileStream(path, FileMode.Open, FileSystemRights.Read | FileSystemRights.Delete,
                    FileShare.Read | FileShare.Delete, 4096, FileOptions.None)) {
                    if (!expected.Equals(IdentityOf(file))) return false;
                    FileDisposition disposition = new FileDisposition { DeleteFile = 1 };
                    // Delete by this verified file handle, never by an unchecked path.
                    return SetFileInformationByHandle(file.SafeFileHandle, 4, ref disposition, (uint)Marshal.SizeOf(typeof(FileDisposition)));
                }
            } catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            catch { return false; }
        }

        private static bool TryGetProcessPath(int processId, out string path) {
            path = null;
            IntPtr handle = OpenProcess(0x1000, false, processId); // PROCESS_QUERY_LIMITED_INFORMATION
            if (handle == IntPtr.Zero) return false;
            try {
                StringBuilder value = new StringBuilder(32768);
                int size = value.Capacity;
                if (!QueryFullProcessImageName(handle, 0, value, ref size)) return false;
                path = value.ToString();
                return !String.IsNullOrEmpty(path);
            } finally { CloseHandle(handle); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ByHandleFileInformation {
            public uint Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct FileDisposition { public byte DeleteFile; }
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, ref FileDisposition information, uint bufferSize);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
