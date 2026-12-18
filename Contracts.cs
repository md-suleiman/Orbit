using System;
using System.Collections.Generic;

namespace CodexSwitcher {
    public sealed class AppInstall {
        public string Version = "";
        public string AliasPath = "";
        public List<string> PackageRoots = new List<string>();
    }
    public interface IHost {
        AppInstall DetectApp();
        void RequireIdle(AppInstall app);
        byte[] ReadAuth(); // Null only if absent. Never include contents in exceptions.
        void ReplaceAuth(byte[] expectedCurrent, byte[] replacement); // Compare-and-replace; no blind overwrite.
        byte[] LoadVault(); // Encrypted bytes, or null.
        void SaveVault(byte[] encrypted); // Atomic private local write.
        byte[] Protect(byte[] plain);
        byte[] Unprotect(byte[] encrypted);
        void OpenApp(AppInstall app);
        void OpenLink(string uri);
    }
    public sealed class Identity {
        public string Key = "";
        public string AccountId = "";
        public string UserId = "";
        public string Email = "";
    }
    public sealed class Profile {
        public string Id = "";
        public string Label = "";
        public string AuthBase64 = "";
        public string IdentityKey = "";
        public string Email = "";
        public string AccountId = "";
        public string VerifiedVersion = "";
        public string ThreadLink = "";
        public string UpdatedUtc = "";
    }
    public sealed class Vault {
        public int Schema = 1;
        public List<Profile> Profiles = new List<Profile>();
        public string PendingProfileId = "";
        public string PendingVersion = "";
        public string RecoveryBase64 = "";
        public string RecoveryIdentityKey = "";
    }
    public sealed class UserError : Exception {
        public UserError(string message) : base(message) {}
    }
}
