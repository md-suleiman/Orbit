using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CodexSwitcher {
    // This engine handles exact credential snapshots. JWT claims are local display
    // metadata only: parsing them is NOT verification of the desktop's identity.
    public sealed class Engine {
        private const int MaxAuthBytes = 65536;
        private const int MaxVaultBytes = 4 * 1024 * 1024;
        private readonly IHost host;
        private Vault data;
        private bool persistenceUncertain;
        public Vault Data { get { return data; } }

        public Engine(IHost host) {
            if (host == null) throw new ArgumentNullException("host");
            this.host = host;
            try {
                byte[] encrypted = host.LoadVault();
                if (encrypted == null) { data = new Vault(); return; }
                if (encrypted.Length == 0 || encrypted.Length > MaxVaultBytes)
                    throw new UserError("The saved profile vault has an unsupported size. It was not changed.");
                byte[] plain = host.Unprotect(encrypted);
                try {
                    if (plain == null || plain.Length == 0 || plain.Length > MaxVaultBytes)
                        throw new UserError("The saved profile vault could not be read. It was not changed.");
                    string serialized = new UTF8Encoding(false, true).GetString(plain);
                    Dictionary<string, object> envelope = Json().DeserializeObject(serialized) as Dictionary<string, object>;
                    object schema;
                    object profileArray;
                    if (envelope == null || !envelope.TryGetValue("Schema", out schema) || !(schema is int) || (int)schema != 1 ||
                        !envelope.TryGetValue("Profiles", out profileArray) || !(profileArray is IList) || !envelope.ContainsKey("PendingProfileId") ||
                        !envelope.ContainsKey("PendingVersion") || !envelope.ContainsKey("RecoveryBase64") || !envelope.ContainsKey("RecoveryIdentityKey"))
                        throw new UserError("The saved profile vault has an unsupported or incomplete schema. It was not changed.");
                    data = Json().Deserialize<Vault>(serialized);
                    ValidateVault(data);
                } finally { if (plain != null) Array.Clear(plain, 0, plain.Length); }
            } catch (UserError) { throw; }
              catch { throw new UserError("The saved profile vault could not be decrypted or validated for this Windows user. It was not changed."); }
        }

        public static Identity Inspect(byte[] raw) {
            try {
                if (raw == null || raw.Length == 0 || raw.Length > MaxAuthBytes)
                    throw new UserError("No supported ChatGPT sign-in was found in the authentication file.");
                string text = new UTF8Encoding(false, true).GetString(raw);
                Dictionary<string, object> auth = Json().DeserializeObject(text) as Dictionary<string, object>;
                if (auth == null || Text(auth, "auth_mode") != "chatgpt")
                    throw new UserError("Orbit supports only the recognized ChatGPT sign-in file format. The existing file was not changed.");
                if (Text(auth, "OPENAI_API_KEY").Length != 0)
                    throw new UserError("The authentication file mixes API-key and ChatGPT credentials. Orbit will not switch that format.");
                Dictionary<string, object> tokens = Object(auth, "tokens");
                string account = Required(tokens, "account_id", 512);
                Required(tokens, "access_token", MaxAuthBytes);
                Required(tokens, "refresh_token", MaxAuthBytes);
                string idToken = Required(tokens, "id_token", MaxAuthBytes);
                string[] segments = idToken.Split('.');
                if (segments.Length != 3 || segments[0].Length == 0 || segments[1].Length == 0 || segments[2].Length == 0)
                    throw new UserError("The saved sign-in contains an unsupported identity token. Sign in through the official app again.");
                if (!Regex.IsMatch(segments[0], "\\A[A-Za-z0-9_-]+\\z") ||
                    !Regex.IsMatch(segments[1], "\\A[A-Za-z0-9_-]+\\z") ||
                    !Regex.IsMatch(segments[2], "\\A[A-Za-z0-9_-]+\\z"))
                    throw new UserError("The saved sign-in contains an unsupported identity token. Sign in through the official app again.");
                string payloadText = new UTF8Encoding(false, true).GetString(DecodeUrl(segments[1]));
                Dictionary<string, object> payload = Json().DeserializeObject(payloadText) as Dictionary<string, object>;
                if (payload == null) throw new UserError("The saved sign-in has no usable identity metadata.");
                Dictionary<string, object> claims = OptionalObject(payload, "https://api.openai.com/auth");
                CheckClaimAccount(claims, account);
                CheckClaimAccount(payload, account);
                string user = claims == null ? "" : Text(claims, "chatgpt_user_id");
                if (String.IsNullOrWhiteSpace(user)) user = Text(payload, "sub");
                if (!SafeIdentifier(user, 512) || !SafeIdentifier(account, 512))
                    throw new UserError("The saved sign-in has no usable account/workspace identity metadata.");
                string email = Text(payload, "email");
                if (email.Length == 0) {
                    Dictionary<string, object> profile = OptionalObject(payload, "https://api.openai.com/profile");
                    if (profile != null) email = Text(profile, "email");
                }
                email = DisplayEmail(email);
                string keyMaterial = account.Length.ToString(CultureInfo.InvariantCulture) + ":" + account + user.Length.ToString(CultureInfo.InvariantCulture) + ":" + user;
                string key;
                using (SHA256 sha = SHA256.Create()) {
                    key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(keyMaterial))).Replace("-", "").ToLowerInvariant();
                }
                return new Identity { Key = key, AccountId = account, UserId = user, Email = email };
            } catch (UserError) { throw; }
              catch { throw new UserError("The authentication file is not a supported ChatGPT sign-in snapshot. Its contents were not changed or displayed."); }
        }

        public string Capture(string label) {
            Ready(); NoPending();
            label = CleanLabel(label);
            try {
                AppInstall app = App();
                host.RequireIdle(app);
                byte[] raw = host.ReadAuth();
                Identity identity = Inspect(raw);
                Vault next = Copy(data);
                Profile profile = FindIdentity(next, identity.Key);
                if (profile == null) {
                    if (next.Profiles.Count >= 20) throw new UserError("Orbit stores at most 20 profiles.");
                    profile = new Profile { Id = Guid.NewGuid().ToString("N") };
                    next.Profiles.Add(profile);
                }
                profile.Label = label;
                UpdateSnapshot(profile, raw, identity);
                Save(next);
                return profile.Id;
            } catch (UserError) { throw; }
              catch { throw new UserError("The current sign-in could not be saved. No application credentials were changed."); }
        }

        public void Switch(string id) {
            Ready(); NoPending();
            try {
                Profile selected = GetProfile(data, id);
                AppInstall app = App();
                host.RequireIdle(app);
                byte[] current = host.ReadAuth();
                Identity currentIdentity = Inspect(current);
                Profile currentProfile = FindIdentity(data, currentIdentity.Key);
                if (currentProfile == null)
                    throw new UserError("Save the current sign-in as a profile before switching, so it can be recovered.");
                byte[] target = AuthBytes(selected.AuthBase64);
                Identity targetIdentity = Inspect(target);
                MatchProfile(selected, targetIdentity);
                if (currentIdentity.Key == targetIdentity.Key)
                    throw new UserError("That profile already matches the current authentication file. Open the app and use the account/workspace verification action.");
                Vault next = Copy(data);
                UpdateSnapshot(GetProfile(next, currentProfile.Id), current, currentIdentity);
                next.PendingProfileId = selected.Id;
                next.PendingVersion = app.Version;
                next.RecoveryBase64 = Convert.ToBase64String(current);
                next.RecoveryIdentityKey = currentIdentity.Key;
                Save(next); // Recovery must be durable before touching native auth.
                try {
                    SameVersion(app.Version);
                    host.RequireIdle(app);
                    host.ReplaceAuth(current, target);
                    host.OpenApp(app);
                } catch (UserError ex) {
                    throw new UserError("The switch remains unconfirmed and recovery is saved. " + ex.Message);
                } catch {
                    throw new UserError("The switch did not finish or could not be launched. Recovery remains saved. Check the desktop account before confirming, or close its processes and use Restore previous sign-in.");
                }
            } catch (UserError) { throw; }
              catch { throw new UserError("The switch could not be prepared. Check the pending status before taking another action."); }
        }

        // The UI must obtain explicit human attestation of the exact native
        // account AND workspace before invoking either confirmation method.
        public void Confirm() {
            Ready(); RequirePending();
            try {
                SameVersion(data.PendingVersion);
                Profile target = GetProfile(data, data.PendingProfileId);
                byte[] raw = host.ReadAuth();
                Identity identity = Inspect(raw);
                MatchProfile(target, identity);
                Vault next = Copy(data);
                Profile confirmed = GetProfile(next, target.Id);
                UpdateSnapshot(confirmed, raw, identity);
                confirmed.VerifiedVersion = next.PendingVersion;
                ClearPending(next);
                Save(next);
            } catch (UserError) { throw; }
              catch { throw new UserError("The selected account/workspace could not be confirmed. Recovery remains saved."); }
        }

        public void ConfirmCurrent(string id) {
            Ready();
            if (data.PendingProfileId.Length != 0) {
                if (data.PendingProfileId != id)
                    throw new UserError("The pending switch is for another profile. Select that profile to confirm, or restore the previous sign-in.");
                Confirm(); return;
            }
            try {
                Profile selected = GetProfile(data, id);
                AppInstall app = App();
                byte[] raw = host.ReadAuth();
                Identity identity = Inspect(raw);
                MatchProfile(selected, identity);
                Vault next = Copy(data);
                Profile confirmed = GetProfile(next, id);
                UpdateSnapshot(confirmed, raw, identity);
                confirmed.VerifiedVersion = app.Version;
                Save(next);
            } catch (UserError) { throw; }
              catch { throw new UserError("The current account/workspace could not be confirmed. No application credentials were changed."); }
        }

        public void Rollback() {
            Ready(); RequirePending();
            try {
                AppInstall app = App();
                host.RequireIdle(app);
                byte[] recovery = AuthBytes(data.RecoveryBase64);
                Identity recoveryIdentity = Inspect(recovery);
                if (recoveryIdentity.Key != data.RecoveryIdentityKey)
                    throw new UserError("The recovery snapshot did not pass its identity check. Nothing was overwritten.");
                Profile target = GetProfile(data, data.PendingProfileId);
                byte[] current = host.ReadAuth();
                Identity currentIdentity = current == null ? null : Inspect(current);
                if (currentIdentity != null && currentIdentity.Key != target.IdentityKey && currentIdentity.Key != recoveryIdentity.Key)
                    throw new UserError("A different sign-in now occupies the authentication file. Recovery was kept, and that sign-in was not overwritten.");
                Vault next = Copy(data);
                if (currentIdentity != null && currentIdentity.Key == target.IdentityKey)
                    UpdateSnapshot(GetProfile(next, target.Id), current, currentIdentity);
                if (currentIdentity != null && currentIdentity.Key == recoveryIdentity.Key) {
                    // Already back on the original identity: retain its latest
                    // refresh tokens instead of restoring an older snapshot.
                    recovery = current;
                    next.RecoveryBase64 = Convert.ToBase64String(current);
                    UpdateSnapshot(FindIdentity(next, recoveryIdentity.Key), current, currentIdentity);
                }
                Save(next); // Preserve refreshed target tokens before replacement.
                host.RequireIdle(app);
                host.ReplaceAuth(current, recovery);
                Vault complete = Copy(data);
                UpdateSnapshot(FindIdentity(complete, recoveryIdentity.Key), recovery, Inspect(recovery));
                ClearPending(complete);
                Save(complete);
            } catch (UserError) { throw; }
              catch { throw new UserError("The previous sign-in could not be restored. Recovery remains saved; no unrelated sign-in was intentionally overwritten."); }
        }

        public void Launch() {
            Ready();
            try { host.OpenApp(App()); }
            catch (UserError) { throw; }
            catch { throw new UserError("The ChatGPT desktop app could not be opened."); }
        }

        public Profile SelectedCurrent() {
            Ready();
            try {
                byte[] raw = host.ReadAuth();
                return raw == null ? null : FindIdentity(data, Inspect(raw).Key);
            } catch (UserError) { throw; }
              catch { throw new UserError("The current authentication-file identity could not be read."); }
        }

        public void Forget(string id) {
            Ready(); NoPending();
            var next = Copy(data);
            next.Profiles.Remove(GetProfile(next,id));
            Save(next);
        }

        public void SaveThread(string id, string link) {
            Ready(); NoPending();
            link = CheckedThreadLink(link);
            Vault next = Copy(data);
            GetProfile(next, id).ThreadLink = link;
            Save(next);
        }

        public void OpenThread(string id) {
            Ready(); NoPending();
            Profile profile = RequireVerifiedCurrent(id);
            string link = CheckedThreadLink(profile.ThreadLink);
            try { host.OpenLink(link); }
            catch (UserError) { throw; }
            catch { throw new UserError("The saved local chat could not be opened."); }
        }

        private Profile RequireVerifiedCurrent(string id) {
            try {
                Profile profile = GetProfile(data, id);
                AppInstall app = App();
                MatchProfile(profile, Inspect(host.ReadAuth()));
                if (profile.VerifiedVersion != app.Version)
                    throw new UserError("Check the selected account and workspace in this desktop app version, then use the verification action before opening a project or saved chat.");
                return profile;
            } catch (UserError) { throw; }
              catch { throw new UserError("The selected account/workspace could not be checked. Open and verify it in the official app first."); }
        }

        private AppInstall App() {
            AppInstall app = host.DetectApp();
            if (app == null || !SafeIdentifier(app.Version, 128))
                throw new UserError("The installed ChatGPT desktop version could not be identified.");
            return app;
        }
        private void SameVersion(string expected) {
            if (App().Version != expected)
                throw new UserError("The desktop app version changed. Restore the previous sign-in if a switch is pending, then test the new version before confirming it.");
        }
        private void Ready() {
            if (persistenceUncertain)
                throw new UserError("A vault write failed. Close and reopen Orbit so it can recover the saved state before another action.");
        }
        private void NoPending() {
            if (data.PendingProfileId.Length != 0)
                throw new UserError("A switch is awaiting verification. Confirm its exact account/workspace or restore the previous sign-in first.");
        }
        private void RequirePending() {
            if (data.PendingProfileId.Length == 0 || data.RecoveryBase64.Length == 0)
                throw new UserError("There is no pending switch with a saved recovery snapshot.");
        }
        private void Save(Vault next) {
            byte[] plain = null;
            try {
                ValidateVault(next);
                plain = Encoding.UTF8.GetBytes(Json().Serialize(next));
                if (plain.Length > MaxVaultBytes) throw new UserError("The profile vault is too large to save.");
                byte[] encrypted = host.Protect(plain);
                if (encrypted == null || encrypted.Length == 0 || encrypted.Length > MaxVaultBytes)
                    throw new UserError("The profile vault could not be protected for this Windows user.");
                try { host.SaveVault(encrypted); }
                catch {
                    persistenceUncertain = true;
                    throw new UserError("The profile vault could not be saved. Close and reopen Orbit to check its persisted recovery state.");
                }
                data = next;
            } catch (UserError) { throw; }
              catch { throw new UserError("The profile vault could not be protected or validated. No further switching action was performed."); }
            finally { if (plain != null) Array.Clear(plain, 0, plain.Length); }
        }

        private static JavaScriptSerializer Json() {
            return new JavaScriptSerializer { MaxJsonLength = MaxVaultBytes, RecursionLimit = 32 };
        }
        private static void ValidateVault(Vault vault) {
            if (vault == null || vault.Schema != 1 || vault.Profiles == null || vault.Profiles.Count > 20)
                throw new UserError("The saved profile vault has an unsupported schema or size. It was not changed.");
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (Profile profile in vault.Profiles) {
                if (profile == null || profile.Id == null || !Regex.IsMatch(profile.Id, "\\A[A-Za-z0-9_-]{1,80}\\z") ||
                    !ids.Add(profile.Id) || profile.IdentityKey == null || !keys.Add(profile.IdentityKey))
                    throw new UserError("The saved profile vault contains invalid or duplicate profile identities. It was not changed.");
                if (profile.Label != CleanLabel(profile.Label) || profile.Email == null || profile.Email.Length > 254 ||
                    profile.AccountId == null || profile.VerifiedVersion == null || profile.VerifiedVersion.Length > 128 ||
                    profile.ThreadLink == null || profile.UpdatedUtc == null || profile.UpdatedUtc.Length > 80)
                    throw new UserError("The saved profile metadata is not valid. It was not changed.");
                if ((profile.VerifiedVersion.Length != 0 && !SafeIdentifier(profile.VerifiedVersion, 128)) ||
                    (profile.UpdatedUtc.Length != 0 && !SafeIdentifier(profile.UpdatedUtc, 80)))
                    throw new UserError("The saved profile metadata contains unsupported control characters.");
                Identity identity = Inspect(AuthBytes(profile.AuthBase64));
                MatchProfile(profile, identity);
                if (profile.Email != identity.Email)
                    throw new UserError("The saved profile display identity does not match its credential snapshot.");
                if (profile.ThreadLink.Length != 0 && CheckedThreadLink(profile.ThreadLink) != profile.ThreadLink)
                    throw new UserError("A saved thread link is not in the supported format.");
            }
            if (vault.PendingProfileId == null || vault.PendingVersion == null || vault.RecoveryBase64 == null || vault.RecoveryIdentityKey == null)
                throw new UserError("The saved recovery state is incomplete. It was not changed.");
            if (vault.PendingProfileId.Length == 0) {
                if (vault.PendingVersion.Length != 0 || vault.RecoveryBase64.Length != 0 || vault.RecoveryIdentityKey.Length != 0)
                    throw new UserError("The saved recovery state is inconsistent. It was not changed.");
            } else {
                Profile target = GetProfile(vault, vault.PendingProfileId);
                Identity recovery = Inspect(AuthBytes(vault.RecoveryBase64));
                if (!SafeIdentifier(vault.PendingVersion, 128) || recovery.Key != vault.RecoveryIdentityKey ||
                    FindIdentity(vault, recovery.Key) == null || recovery.Key == target.IdentityKey)
                    throw new UserError("The saved recovery snapshot is inconsistent. It was not changed.");
            }
        }
        private static byte[] AuthBytes(string encoded) {
            if (String.IsNullOrEmpty(encoded) || encoded.Length > ((MaxAuthBytes + 2) / 3) * 4)
                throw new UserError("A saved credential snapshot is missing or too large.");
            try {
                byte[] raw = Convert.FromBase64String(encoded);
                if (raw.Length == 0 || raw.Length > MaxAuthBytes) throw new FormatException();
                return raw;
            } catch { throw new UserError("A saved credential snapshot could not be decoded."); }
        }
        private static void MatchProfile(Profile profile, Identity identity) {
            if (profile == null || identity == null || profile.IdentityKey != identity.Key || profile.AccountId != identity.AccountId)
                throw new UserError("The authentication-file identity does not match the selected account/workspace. Nothing was confirmed.");
        }
        private static void UpdateSnapshot(Profile profile, byte[] raw, Identity identity) {
            if (profile == null) throw new UserError("The original profile could not be found in the recovery vault.");
            profile.AuthBase64 = Convert.ToBase64String(raw);
            profile.IdentityKey = identity.Key;
            profile.Email = identity.Email;
            profile.AccountId = identity.AccountId;
            profile.UpdatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        }
        private static Profile GetProfile(Vault vault, string id) {
            if (id != null) foreach (Profile profile in vault.Profiles) if (profile.Id == id) return profile;
            throw new UserError("Choose a saved profile first.");
        }
        private static Profile FindIdentity(Vault vault, string identityKey) {
            foreach (Profile profile in vault.Profiles) if (profile.IdentityKey == identityKey) return profile;
            return null;
        }
        private static Vault Copy(Vault source) {
            Vault result = new Vault {
                Schema = source.Schema, PendingProfileId = source.PendingProfileId,
                PendingVersion = source.PendingVersion, RecoveryBase64 = source.RecoveryBase64,
                RecoveryIdentityKey = source.RecoveryIdentityKey
            };
            foreach (Profile p in source.Profiles) result.Profiles.Add(new Profile {
                Id = p.Id, Label = p.Label, AuthBase64 = p.AuthBase64, IdentityKey = p.IdentityKey,
                Email = p.Email, AccountId = p.AccountId, VerifiedVersion = p.VerifiedVersion,
                ThreadLink = p.ThreadLink, UpdatedUtc = p.UpdatedUtc
            });
            return result;
        }
        private static void ClearPending(Vault vault) {
            vault.PendingProfileId = ""; vault.PendingVersion = "";
            vault.RecoveryBase64 = ""; vault.RecoveryIdentityKey = "";
        }
        private static string CleanLabel(string label) {
            if (label == null) throw new UserError("Enter a profile label.");
            label = label.Trim();
            if (label.Length == 0 || label.Length > 80)
                throw new UserError("Use a profile label between 1 and 80 characters.");
            foreach (char c in label) if (Char.IsControl(c)) throw new UserError("The profile label cannot contain control characters.");
            return label;
        }
        private static string CheckedThreadLink(string link) {
            link = link == null ? "" : link.Trim();
            if (!Regex.IsMatch(link, "\\Acodex://threads/[A-Za-z0-9_-]{1,128}\\z", RegexOptions.CultureInvariant))
                throw new UserError("Use an original local chat link in the form codex://threads/<thread-id>, with no query string or fragment.");
            return link;
        }
        private static Dictionary<string, object> Object(Dictionary<string, object> parent, string key) {
            Dictionary<string, object> value = OptionalObject(parent, key);
            if (value == null) throw new UserError("The authentication file has an unsupported token structure.");
            return value;
        }
        private static Dictionary<string, object> OptionalObject(Dictionary<string, object> parent, string key) {
            object value;
            if (!parent.TryGetValue(key, out value) || value == null) return null;
            Dictionary<string, object> result = value as Dictionary<string, object>;
            if (result == null) throw new UserError("The saved sign-in contains unsupported identity metadata.");
            return result;
        }
        private static string Text(Dictionary<string, object> parent, string key) {
            object value;
            if (!parent.TryGetValue(key, out value) || value == null) return "";
            string text = value as string;
            if (text == null) throw new UserError("The saved sign-in contains unsupported identity metadata.");
            return text;
        }
        private static string Required(Dictionary<string, object> parent, string key, int limit) {
            string value = Text(parent, key);
            if (!SafeIdentifier(value, limit)) throw new UserError("The authentication file is missing a required ChatGPT sign-in value.");
            return value;
        }
        private static bool SafeIdentifier(string value, int max) {
            if (String.IsNullOrWhiteSpace(value) || value.Length > max) return false;
            foreach (char c in value) if (Char.IsControl(c)) return false;
            return true;
        }
        private static void CheckClaimAccount(Dictionary<string, object> claims, string expected) {
            if (claims == null) return;
            object present;
            if (claims.TryGetValue("chatgpt_account_id", out present) && present != null && Text(claims, "chatgpt_account_id") != expected)
                throw new UserError("The saved sign-in contains conflicting account/workspace identities. Sign in through the official app again.");
        }
        private static string DisplayEmail(string value) {
            if (value.Length == 0 || value.Length > 254 || value.IndexOf('@') < 1) return "";
            foreach (char c in value) if (Char.IsControl(c)) return "";
            return value;
        }
        private static byte[] DecodeUrl(string value) {
            string normalized = value.Replace('-', '+').Replace('_', '/');
            int remainder = normalized.Length % 4;
            if (remainder == 1) throw new FormatException();
            if (remainder != 0) normalized += new string('=', 4 - remainder);
            return Convert.FromBase64String(normalized);
        }
    }
}
