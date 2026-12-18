using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;

namespace CodexSwitcher {
    // Core fixtures use this in-memory host. Optional TEST_BUILD native checks
    // use private temporary synthetic files, never real .codex or app control.
    // The reversible fake envelope below is TEST DATA ONLY, not encryption.
    internal sealed class FakeHost : IHost {
        public AppInstall App = new AppInstall { Version = "26.1212.4238.0", AliasPath = "fixture-app.exe" };
        public byte[] Auth;
        public byte[] VaultBytes;
        public byte[] VaultAtReplace;
        public bool IdleBlocked;
        public bool FailReplace;
        public bool FailSave;
        public bool FailOpen;
        public byte[] Interloper;
        public int AuthWrites;
        public int AppOpens;
        public readonly List<string> Events = new List<string>();
        public readonly List<byte[]> SavedVaults = new List<byte[]>();
        public readonly List<string> Links = new List<string>();
        static readonly byte[] Prefix = Encoding.ASCII.GetBytes("TEST-ONLY-ENVELOPE:");

        public AppInstall DetectApp() { return App; }
        public void RequireIdle(AppInstall app) {
            Events.Add("idle");
            if (IdleBlocked) throw new UserError("Fixture app is running.");
        }
        public byte[] ReadAuth() { return Copy(Auth); }
        public void ReplaceAuth(byte[] expectedCurrent, byte[] replacement) {
            Events.Add("replace");
            VaultAtReplace = Copy(VaultBytes);
            if (Interloper != null) { Auth = Copy(Interloper); Interloper = null; }
            if (!Same(expectedCurrent, Auth)) throw new UserError("Fixture authentication changed concurrently.");
            if (FailReplace) throw new UserError("Fixture replacement failed.");
            Auth = Copy(replacement);
            AuthWrites++;
        }
        public byte[] LoadVault() { return Copy(VaultBytes); }
        public void SaveVault(byte[] encrypted) {
            Events.Add("save");
            if (FailSave) throw new UserError("Fixture save failed.");
            VaultBytes = Copy(encrypted);
            SavedVaults.Add(Copy(encrypted));
        }
        public byte[] Protect(byte[] plain) {
            byte[] result = new byte[Prefix.Length + plain.Length];
            Buffer.BlockCopy(Prefix, 0, result, 0, Prefix.Length);
            for (int i = 0; i < plain.Length; i++) result[Prefix.Length + i] = (byte)(plain[i] ^ 0x5a);
            return result;
        }
        public byte[] Unprotect(byte[] encrypted) {
            if (encrypted == null || encrypted.Length < Prefix.Length) throw new UserError("Fixture envelope invalid.");
            for (int i = 0; i < Prefix.Length; i++) if (encrypted[i] != Prefix[i]) throw new UserError("Fixture envelope invalid.");
            byte[] result = new byte[encrypted.Length - Prefix.Length];
            for (int i = 0; i < result.Length; i++) result[i] = (byte)(encrypted[Prefix.Length + i] ^ 0x5a);
            return result;
        }
        public void OpenApp(AppInstall app) {
            Events.Add("open");
            if (FailOpen) throw new UserError("Fixture launch failed.");
            AppOpens++;
        }
        public void OpenLink(string uri) { Links.Add(uri); }
        public static byte[] Copy(byte[] bytes) { return bytes == null ? null : (byte[])bytes.Clone(); }
        public static bool Same(byte[] left, byte[] right) {
            if (left == null || right == null) return left == right;
            if (left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++) if (left[i] != right[i]) return false;
            return true;
        }
        public Vault DecodeVault(byte[] encrypted) {
            return new JavaScriptSerializer().Deserialize<Vault>(Encoding.UTF8.GetString(Unprotect(encrypted)));
        }
        public void ResetObservations() {
            Events.Clear(); SavedVaults.Clear(); Links.Clear(); AuthWrites = 0; AppOpens = 0; VaultAtReplace = null;
        }
    }

    internal sealed class Fixture {
        public FakeHost Host;
        public Engine Engine;
        public string A;
        public string B;
    }

    internal static class Tests {
        static int passed;
        static int failed;
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        const string ThreadLink = "codex://threads/11111111-2222-4333-8444-555555555555";

        public static int Main(string[] args) {
            Run("valid synthetic identity is parsed", delegate {
                Identity identity = Engine.Inspect(Auth("workspace-a", "user-a", "r1"));
                Check(identity.AccountId == "workspace-a", "Workspace identity must match.");
                Check(identity.UserId == "user-a", "User identity must match.");
                Check(!String.IsNullOrEmpty(identity.Key), "Identity key must be present.");
            });
            Run("unsupported authentication mode is rejected", delegate {
                ExpectError(delegate { Engine.Inspect(Encoding.UTF8.GetBytes("{\"auth_mode\":\"apikey\",\"OPENAI_API_KEY\":\"synthetic\"}")); });
                Dictionary<string, object> mixed = AuthObject("workspace-a", "user-a", "r1");
                mixed["OPENAI_API_KEY"] = "synthetic-api-key";
                ExpectError(delegate { Engine.Inspect(Encode(mixed)); });
            });
            Run("malformed and missing authentication fields are rejected", delegate {
                ExpectError(delegate { Engine.Inspect(Encoding.UTF8.GetBytes("not-json")); });
                ExpectError(delegate { Engine.Inspect(Encoding.UTF8.GetBytes("{\"auth_mode\":\"chatgpt\",\"tokens\":{}}")); });
                Dictionary<string, object> doc = AuthObject("workspace-a", "user-a", "r1");
                ((Dictionary<string, object>)doc["tokens"]).Remove("refresh_token");
                ExpectError(delegate { Engine.Inspect(Encode(doc)); });
            });
            Run("conflicting workspace claims are rejected", delegate {
                Dictionary<string, object> doc = AuthObject("workspace-a", "user-a", "r1");
                ((Dictionary<string, object>)doc["tokens"])["account_id"] = "different-workspace";
                ExpectError(delegate { Engine.Inspect(Encode(doc)); });
            });
            Run("same user in two workspaces has two identities", delegate {
                Identity personal = Engine.Inspect(Auth("workspace-personal", "same-user", "r1"));
                Identity business = Engine.Inspect(Auth("workspace-business", "same-user", "r1"));
                Check(personal.Key != business.Key, "Workspace must contribute to context identity.");
            });
            Run("capture stays unverified until confirmation", delegate {
                FakeHost host = new FakeHost { Auth = Auth("workspace-a", "user-a", "r1") };
                Engine engine = new Engine(host);
                string id = engine.Capture("Main");
                Check(String.IsNullOrEmpty(Find(engine, id).VerifiedVersion), "Capture cannot claim desktop verification.");
                Check(String.IsNullOrEmpty(engine.Data.PendingProfileId), "Capture cannot create a switch transaction.");
                engine.ConfirmCurrent(id);
                Check(Find(engine, id).VerifiedVersion == host.App.Version, "User confirmation must bind app version.");
                Check(host.AuthWrites == 0, "Capture/confirmation must not mutate active authentication.");
            });
            Run("current confirmation rejects another identity", delegate {
                FakeHost host = new FakeHost { Auth = Auth("workspace-a", "user-a", "r1") };
                Engine engine = new Engine(host);
                string id = engine.Capture("Main");
                host.Auth = Auth("workspace-b", "user-b", "r1");
                ExpectError(delegate { engine.ConfirmCurrent(id); });
                Check(String.IsNullOrEmpty(Find(engine, id).VerifiedVersion), "Wrong identity must not be verified.");
                Check(host.AuthWrites == 0, "Failed confirmation must not replace authentication.");
            });
            Run("duplicate capture refreshes one saved identity", delegate {
                FakeHost host = new FakeHost { Auth = Auth("workspace-a", "user-a", "r1") };
                Engine engine = new Engine(host);
                string first = engine.Capture("Main");
                host.Auth = Auth("workspace-a", "user-a", "r2");
                string second = engine.Capture("Main refreshed");
                Check(first == second && engine.Data.Profiles.Count == 1, "Duplicate identity must update the existing entry.");
                Check(FakeHost.Same(ProfileAuth(Find(engine, first)), host.Auth), "Capture must preserve current raw refresh state.");
            });
            Run("switch preserves outgoing refreshed raw authentication", delegate {
                Fixture f = Prepare();
                byte[] outgoing = Auth("workspace-a", "user-a", "r-new");
                f.Host.Auth = outgoing;
                byte[] target = ProfileAuth(Find(f.Engine, f.B));
                f.Engine.Switch(f.B);
                Check(FakeHost.Same(ProfileAuth(Find(f.Engine, f.A)), outgoing), "Outgoing refresh changes must be saved exactly.");
                Check(FakeHost.Same(f.Host.Auth, target), "Switch must restore the selected complete saved authentication.");
            });
            Run("unknown current identity prevents switching", delegate {
                Fixture f = Prepare();
                byte[] unknown = Auth("workspace-other", "user-other", "r1");
                f.Host.Auth = unknown;
                ExpectError(delegate { f.Engine.Switch(f.B); });
                Check(f.Host.AuthWrites == 0 && FakeHost.Same(f.Host.Auth, unknown), "Unknown current identity must remain untouched.");
            });
            Run("running app blocks authentication changes", delegate {
                Fixture f = Prepare();
                f.Host.IdleBlocked = true;
                ExpectError(delegate { f.Engine.Switch(f.B); });
                Check(f.Host.AuthWrites == 0, "Idle check must precede authentication replacement.");
                Check(f.Host.Events.IndexOf("replace") < 0, "Replacement must not be attempted while blocked.");
            });
            Run("encrypted recovery is persisted before replacement", delegate {
                Fixture f = Prepare();
                byte[] original = FakeHost.Copy(f.Host.Auth);
                f.Engine.Switch(f.B);
                Check(f.Host.Events.IndexOf("save") >= 0 && f.Host.Events.IndexOf("save") < f.Host.Events.IndexOf("replace"), "Recovery must be durable before replacement.");
                Check(f.Host.SavedVaults.Count > 0, "Encrypted vault must be saved.");
                Vault staged = f.Host.DecodeVault(f.Host.VaultAtReplace);
                Check(staged.PendingProfileId == f.B, "Recovery must identify destination.");
                Check(staged.PendingVersion == f.Host.App.Version, "Recovery must record detected app version.");
                Check(FakeHost.Same(Convert.FromBase64String(staged.RecoveryBase64), original), "Recovery must preserve exact outgoing authentication.");
            });
            Run("failed vault save prevents authentication replacement", delegate {
                Fixture f = Prepare();
                byte[] original = FakeHost.Copy(f.Host.Auth);
                f.Host.FailSave = true;
                ExpectError(delegate { f.Engine.Switch(f.B); });
                Check(f.Host.AuthWrites == 0 && FakeHost.Same(f.Host.Auth, original), "Failed recovery save must not change active authentication.");
            });
            Run("failed replacement remains recoverable after reopening", delegate {
                Fixture f = Prepare();
                byte[] original = FakeHost.Copy(f.Host.Auth);
                f.Host.FailReplace = true;
                ExpectError(delegate { f.Engine.Switch(f.B); });
                Engine reopened = new Engine(f.Host);
                Check(reopened.Data.PendingProfileId == f.B, "Pending switch must survive reopening.");
                Check(FakeHost.Same(Convert.FromBase64String(reopened.Data.RecoveryBase64), original), "Recovery snapshot must survive reopening.");
                Check(FakeHost.Same(f.Host.Auth, original), "Failed replacement must leave original authentication.");
            });
            Run("failed app launch retains pending recovery", delegate {
                Fixture f = Prepare();
                byte[] original = FakeHost.Copy(f.Host.Auth);
                f.Host.FailOpen = true;
                ExpectError(delegate { f.Engine.Switch(f.B); });
                Engine reopened = new Engine(f.Host);
                Check(reopened.Data.PendingProfileId == f.B, "Launch failure must not confirm a switch.");
                Check(FakeHost.Same(Convert.FromBase64String(reopened.Data.RecoveryBase64), original), "Launch failure must retain original recovery.");
                Check(Engine.Inspect(f.Host.Auth).Key == Find(reopened, f.B).IdentityKey, "Replacement can finish even when app launch fails.");
            });
            Run("compare-and-replace failure preserves external change", delegate {
                Fixture f = Prepare();
                byte[] external = Auth("workspace-other", "user-other", "r1");
                f.Host.Interloper = external;
                ExpectError(delegate { f.Engine.Switch(f.B); });
                Engine reopened = new Engine(f.Host);
                Check(reopened.Data.PendingProfileId == f.B, "Concurrent change must leave recovery pending.");
                Check(FakeHost.Same(f.Host.Auth, external), "Concurrent external state must not be overwritten.");
                ExpectError(delegate { reopened.Rollback(); });
            });
            Run("confirmation requires destination identity and same app version", delegate {
                Fixture f = Prepare();
                f.Engine.Switch(f.B);
                f.Host.Auth = Auth("workspace-a", "user-a", "r2");
                ExpectError(delegate { f.Engine.Confirm(); });
                f.Host.Auth = Auth("workspace-b", "user-b", "r2");
                f.Host.App.Version = "26.1213.1.0";
                ExpectError(delegate { f.Engine.Confirm(); });
                Check(f.Engine.Data.PendingProfileId == f.B, "Failed verification must retain recovery.");
                f.Host.App.Version = "26.1212.4238.0";
                f.Engine.Confirm();
                Check(String.IsNullOrEmpty(f.Engine.Data.PendingProfileId), "Successful verification must finish transaction.");
                Check(Find(f.Engine, f.B).VerifiedVersion == f.Host.App.Version, "Verification must use detected app version.");
                Check(FakeHost.Same(ProfileAuth(Find(f.Engine, f.B)), f.Host.Auth), "Confirmation must save refreshed destination authentication.");
            });
            Run("rollback restores original authentication", delegate {
                Fixture f = Prepare();
                byte[] original = FakeHost.Copy(f.Host.Auth);
                f.Engine.Switch(f.B);
                f.Host.Auth = Auth("workspace-b", "user-b", "r-new");
                f.Engine.Rollback();
                Check(FakeHost.Same(f.Host.Auth, original), "Rollback must restore exact source authentication.");
                Check(String.IsNullOrEmpty(f.Engine.Data.PendingProfileId), "Successful rollback must clear pending transaction.");
            });
            Run("rollback refuses a third identity", delegate {
                Fixture f = Prepare();
                f.Engine.Switch(f.B);
                byte[] unknown = Auth("workspace-third", "user-third", "r1");
                f.Host.Auth = unknown;
                int writes = f.Host.AuthWrites;
                ExpectError(delegate { f.Engine.Rollback(); });
                Check(f.Host.AuthWrites == writes && FakeHost.Same(f.Host.Auth, unknown), "Rollback must not overwrite a third identity.");
                Check(f.Engine.Data.PendingProfileId == f.B, "Rejected rollback must retain recovery.");
            });
            Run("wrong context cannot open a saved thread", delegate {
                Fixture f = Prepare();
                f.Engine.SaveThread(f.A, ThreadLink);
                f.Host.Auth = Auth("workspace-b", "user-b", "r1");
                ExpectError(delegate { f.Engine.OpenThread(f.A); });
                Check(f.Host.Links.Count == 0, "Wrong account must not dispatch a thread link.");
            });
            Run("verified matching context opens its saved thread", delegate {
                Fixture f = Prepare();
                f.Engine.SaveThread(f.A, ThreadLink);
                f.Engine.OpenThread(f.A);
                Check(f.Host.Links.Count == 1 && f.Host.Links[0] == ThreadLink, "Matching verified context should open its saved link.");
            });
            Run("invalid thread schemes are rejected", delegate {
                Fixture f = Prepare();
                ExpectError(delegate { f.Engine.SaveThread(f.A, "https://example.test/thread"); });
                ExpectError(delegate { f.Engine.SaveThread(f.A, "codex://settings"); });
                Check(f.Host.Links.Count == 0, "Invalid links must not launch.");
            });
            Run("forgetting a saved login never changes the current file",delegate {
                Fixture f=Prepare();
                var before=f.Host.Auth;
                f.Engine.Forget(f.A);
                Check(f.Engine.Data.Profiles.Count==1 && f.Host.Auth==before && f.Host.AuthWrites==0,"Forget must only change the encrypted vault.");
            });
            Run("recovery cannot be removed by forgetting a profile",delegate {
                Fixture f=Prepare();f.Engine.Switch(f.B);
                ExpectError(delegate{ f.Engine.Forget(f.A); });
                Check(f.Engine.Data.Profiles.Count==2,"Lost a profile during a pending switch.");
            });
            Run("corrupt vault is rejected without modifying authentication", delegate {
                FakeHost host = new FakeHost { Auth = Auth("workspace-a", "user-a", "r1"), VaultBytes = new byte[] { 1, 2, 3 } };
                ExpectError(delegate { new Engine(host); });
                Check(host.AuthWrites == 0, "Corrupt vault must not cause authentication mutation.");
            });
            Run("unknown vault schema is rejected", delegate {
                FakeHost host = new FakeHost { Auth = Auth("workspace-a", "user-a", "r1") };
                host.VaultBytes = host.Protect(Encode(new Vault { Schema = 999 }));
                ExpectError(delegate { new Engine(host); });
                Check(host.AuthWrites == 0, "Unknown schema must not cause authentication mutation.");
            });
            Run("missing vault structure is rejected", delegate {
                FakeHost host = new FakeHost { Auth = Auth("workspace-a", "user-a", "r1") };
                host.VaultBytes = host.Protect(Encoding.UTF8.GetBytes("{}"));
                ExpectError(delegate { new Engine(host); });
                Dictionary<string, object> shape = Json.Deserialize<Dictionary<string, object>>(Json.Serialize(new Vault()));
                shape.Remove("Schema");
                host.VaultBytes = host.Protect(Encode(shape));
                ExpectError(delegate { new Engine(host); });
                shape["Schema"] = 1;
                shape["Profiles"] = new Dictionary<string, object>();
                host.VaultBytes = host.Protect(Encode(shape));
                ExpectError(delegate { new Engine(host); });
                Check(host.AuthWrites == 0, "Incomplete vault must not cause authentication mutation.");
            });
            if (Array.IndexOf(args, "--windows-crypto-test") >= 0) {
                Run("Windows DPAPI memory-only roundtrip", delegate {
                    WindowsHost host = new WindowsHost();
                    byte[] plain = Encoding.UTF8.GetBytes("Synthetic CodexSwitcher crypto self-test. No credentials.");
                    byte[] protectedBytes = host.Protect(plain);
                    Check(!FakeHost.Same(plain, protectedBytes), "DPAPI output must differ from input.");
                    Check(FakeHost.Same(plain, host.Unprotect(protectedBytes)), "DPAPI must roundtrip synthetic bytes.");
                });
            }
#if TEST_BUILD
            if (Array.IndexOf(args, "--windows-native-tests") >= 0) {
                Run("Windows synthetic auth replacement, ACL and stale/absent guards", delegate {
                    WithNativeFixture(delegate(WindowsHost host, string root) {
                        string authFile = Path.Combine(root, "fixture-auth.json");
                        byte[] first = Auth("fixture-workspace", "fixture-user", "first");
                        byte[] second = Auth("fixture-workspace", "fixture-user", "second");
                        Check(host.ReadAuth() == null, "New fixture must have no authentication file.");
                        host.ReplaceAuth(null, first);
                        // A distinct canonical ACL makes this test detect a stage-file
                        // ACL replacing the original ACL. The parent remains private.
                        FileSecurity security = new FileSecurity();
                        security.SetOwner(FixtureOwner());
                        security.SetAccessRuleProtection(true, false);
                        security.AddAccessRule(new FileSystemAccessRule(FixtureOwner(), FileSystemRights.FullControl, AccessControlType.Allow));
                        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.ReadAndExecute, AccessControlType.Allow));
                        File.SetAccessControl(authFile, security);
                        string originalAcl = File.GetAccessControl(authFile, AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
                        host.ReplaceAuth(first, second);
                        Check(FakeHost.Same(host.ReadAuth(), second), "Native replacement must preserve exact supplied bytes.");
                        string replacedAcl = File.GetAccessControl(authFile, AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
                        Check(originalAcl == replacedAcl, "Native replacement must preserve the canonical authentication ACL.");
                        ExpectError(delegate { host.ReplaceAuth(first, first); });
                        Check(FakeHost.Same(host.ReadAuth(), second), "Stale expected bytes must leave the newer file unchanged.");
                        ExpectError(delegate { host.ReplaceAuth(null, first); });
                        Check(FakeHost.Same(host.ReadAuth(), second), "Expected absence must not overwrite an existing file.");
                        File.Delete(authFile); // Synthetic fixture only: simulate missing target during recovery.
                        ExpectError(delegate { host.ReplaceAuth(second, first); });
                        Check(host.ReadAuth() == null, "Expected existing bytes must not create a missing file.");
                        host.ReplaceAuth(null, first);
                        Check(FakeHost.Same(host.ReadAuth(), first), "Explicit absent-target recovery must create exact supplied bytes.");
                        Check(Directory.GetFiles(root, ".codex-switcher-*.tmp", SearchOption.TopDirectoryOnly).Length == 0, "Native operations must clean their staging files.");
                    });
                });
                Run("Windows synthetic encrypted vault create, replace and reload", delegate {
                    WithNativeFixture(delegate(WindowsHost host, string root) {
                        Check(host.LoadVault() == null, "New fixture must have no vault.");
                        byte[] first = Encoding.UTF8.GetBytes("Synthetic vault generation one; no credentials.");
                        byte[] encrypted = host.Protect(first);
                        host.SaveVault(encrypted);
                        WindowsHost reopened = new WindowsHost(root);
                        byte[] loaded = reopened.LoadVault();
                        Check(FakeHost.Same(loaded, encrypted) && !FakeHost.Same(loaded, first), "Vault bytes must be the protected representation.");
                        Check(FakeHost.Same(reopened.Unprotect(loaded), first), "Saved vault must decrypt after reopening the fixture host.");
                        byte[] second = Encoding.UTF8.GetBytes("Synthetic vault generation two; no credentials.");
                        reopened.SaveVault(reopened.Protect(second));
                        Check(FakeHost.Same(host.Unprotect(host.LoadVault()), second), "Replacing an existing vault must persist the new protected contents.");
                        string vaultFolder = Path.Combine(root, "vault");
                        string vaultFile = Path.Combine(vaultFolder, "vault.bin");
                        Check(Directory.GetAccessControl(vaultFolder).AreAccessRulesProtected, "Fixture vault directory must exclude inherited access rules.");
                        Check(File.GetAccessControl(vaultFile).AreAccessRulesProtected, "Fixture vault file must exclude inherited access rules.");
                        Check(Directory.GetFiles(vaultFolder, ".vault-*.tmp", SearchOption.TopDirectoryOnly).Length == 0, "Vault writes must clean their staging files.");
                    });
                });
            }
#endif
            Console.WriteLine("Tests: " + passed + " passed, " + failed + " failed.");
            Console.WriteLine("These checks do not verify official desktop sign-in, process discovery, or thread portability.");
            return failed == 0 ? 0 : 1;
        }

        static void Run(string name, Action test) {
            try { test(); passed++; Console.WriteLine("PASS: " + name); }
            catch (Exception ex) { failed++; Console.WriteLine("FAIL: " + name + " [" + ex.GetType().Name + "]"); }
        }
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        static void ExpectError(Action operation) {
            bool rejected = false;
            try { operation(); } catch (UserError) { rejected = true; }
            Check(rejected, "Expected a controlled rejection.");
        }
        static void ExpectError(Action operation, string requiredMessage) {
            bool rejected = false;
            try { operation(); }
            catch (UserError ex) { rejected = ex.Message.IndexOf(requiredMessage, StringComparison.OrdinalIgnoreCase) >= 0; }
            Check(rejected, "Expected a controlled rejection for the tested reason.");
        }
        static Profile Find(Engine engine, string id) {
            foreach (Profile profile in engine.Data.Profiles) if (profile.Id == id) return profile;
            throw new Exception("Fixture profile missing.");
        }
        static byte[] ProfileAuth(Profile profile) { return Convert.FromBase64String(profile.AuthBase64); }
        static Fixture Prepare() {
            FakeHost host = new FakeHost { Auth = Auth("workspace-a", "user-a", "r1") };
            Engine engine = new Engine(host);
            string a = engine.Capture("Main"); engine.ConfirmCurrent(a);
            host.Auth = Auth("workspace-b", "user-b", "r1");
            string b = engine.Capture("Business"); engine.ConfirmCurrent(b);
            host.Auth = Auth("workspace-a", "user-a", "r1");
            engine.ConfirmCurrent(a);
            host.ResetObservations();
            return new Fixture { Host = host, Engine = engine, A = a, B = b };
        }
        static byte[] Auth(string account, string user, string refresh) { return Encode(AuthObject(account, user, refresh)); }
        static Dictionary<string, object> AuthObject(string account, string user, string refresh) {
            Dictionary<string, object> claims = new Dictionary<string, object> {
                { "sub", user }, { "email", user + "@example.test" },
                { "https://api.openai.com/auth", new Dictionary<string, object> {
                    { "chatgpt_account_id", account }, { "chatgpt_user_id", user }
                } }
            };
            string jwt = B64(Encoding.UTF8.GetBytes("{\"alg\":\"none\"}")) + "." + B64(Encode(claims)) + ".synthetic";
            return new Dictionary<string, object> {
                { "auth_mode", "chatgpt" }, { "OPENAI_API_KEY", null },
                { "tokens", new Dictionary<string, object> {
                    { "id_token", jwt }, { "access_token", "synthetic-access" },
                    { "refresh_token", "synthetic-" + refresh }, { "account_id", account }
                } },
                { "last_refresh", "2026-12-15T00:00:00Z" }
            };
        }
        static byte[] Encode(object value) { return Encoding.UTF8.GetBytes(Json.Serialize(value)); }
        static string B64(byte[] value) { return Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        // Metadata-only folder validation uses the Windows system drive root.
        // No directory is created and no file contents are read by these tests.
#if TEST_BUILD
        static SecurityIdentifier FixtureOwner() {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) { return identity.User; }
        }
        static void WithNativeFixture(Action<WindowsHost, string> check) {
            string temp = Path.GetFullPath(Path.GetTempPath());
            string drive = Path.GetPathRoot(temp);
            if (drive.Length != 3 || drive[1] != ':' || new DriveInfo(drive).DriveType != DriveType.Fixed)
                throw new Exception("Native fixtures require a local fixed-drive temporary folder.");
            string cursor = drive;
            foreach (string component in temp.Substring(drive.Length).Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries)) {
                cursor = Path.Combine(cursor, component);
                FileAttributes attributes = File.GetAttributes(cursor);
                if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
                    throw new Exception("Native fixtures require a temporary folder without junctions or links.");
            }
            string root = Path.Combine(temp, "CodexSwitcher-test-" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(root) || File.Exists(root)) throw new Exception("Fixture path must be fresh.");
            DirectorySecurity security = new DirectorySecurity();
            security.SetOwner(FixtureOwner());
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(FixtureOwner(), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(root, security);
            try { check(new WindowsHost(root), root); }
            finally {
                // Only files created by this fixture/adapter are deleted. No recursive
                // deletion and no real .codex or application-data location is used.
                string authFile = Path.Combine(root, "fixture-auth.json");
                if (File.Exists(authFile)) File.Delete(authFile);
                foreach (string stage in Directory.GetFiles(root, ".codex-switcher-*.tmp", SearchOption.TopDirectoryOnly)) File.Delete(stage);
                string vaultFolder = Path.Combine(root, "vault");
                if (Directory.Exists(vaultFolder)) {
                    string vaultFile = Path.Combine(vaultFolder, "vault.bin");
                    if (File.Exists(vaultFile)) File.Delete(vaultFile);
                    foreach (string stage in Directory.GetFiles(vaultFolder, ".vault-*.tmp", SearchOption.TopDirectoryOnly)) File.Delete(stage);
                    Directory.Delete(vaultFolder, false);
                }
                Directory.Delete(root, false);
            }
        }
#endif
    }
}
