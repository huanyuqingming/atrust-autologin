using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace ATrustAutoLogin
{
    [DataContract]
    public class AppConfig
    {
        [DataMember] public bool Enabled { get; set; }
        [DataMember] public string TargetUrl { get; set; }
        [DataMember] public string Username { get; set; }
        [DataMember] public string Password { get; set; }
        [DataMember] public bool FillUsername { get; set; }
        [DataMember] public bool OverwriteUsername { get; set; }
        [DataMember] public bool AutoClickLogin { get; set; }
        [DataMember] public bool MidnightAutoClickLogin { get; set; }
        [DataMember] public bool PressEnterFallback { get; set; }
        [DataMember] public int PollIntervalMs { get; set; }
        [DataMember] public int CooldownSeconds { get; set; }
        [DataMember] public string ProcessKeywords { get; set; }
        [DataMember] public string TitleKeywords { get; set; }
        [DataMember] public bool EnableCoordinateFallback { get; set; }
        [DataMember] public double FallbackUsernameRelX { get; set; }
        [DataMember] public double FallbackUsernameRelY { get; set; }
        [DataMember] public double FallbackPasswordRelX { get; set; }
        [DataMember] public double FallbackPasswordRelY { get; set; }
        [DataMember] public double FallbackLoginRelX { get; set; }
        [DataMember] public double FallbackLoginRelY { get; set; }
        [DataMember] public bool EnableHotkey { get; set; }

        public static AppConfig CreateDefault()
        {
            return new AppConfig
            {
                Enabled = true,
                TargetUrl = "https://your-atrust-server:4430",
                Username = "",
                Password = "",
                FillUsername = true,
                OverwriteUsername = false,
                AutoClickLogin = true,
                MidnightAutoClickLogin = true,
                PressEnterFallback = true,
                PollIntervalMs = 1000,
                CooldownSeconds = 20,
                ProcessKeywords = "aTrustTray,aTrustAgent,aTrust,aTrustClient,Sangfor,ECApp,msedgewebview2",
                TitleKeywords = "aTrust,零信任,深信服",
                EnableCoordinateFallback = false,
                FallbackUsernameRelX = 0.0,
                FallbackUsernameRelY = 0.0,
                FallbackPasswordRelX = 0.0,
                FallbackPasswordRelY = 0.0,
                FallbackLoginRelX = 0.0,
                FallbackLoginRelY = 0.0,
                EnableHotkey = true
            };
        }

        public AppConfig Clone()
        {
            return (AppConfig)MemberwiseClone();
        }
    }

    public static class ConfigStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ATrustAutoLogin.DPAPI.v1");
        private const string AutoStartRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AutoStartValueName = "ATrustAutoLogin";

        public static string ConfigDir
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(root, "ATrustAutoLogin");
            }
        }

        public static string ConfigFilePath
        {
            get { return Path.Combine(ConfigDir, "config.dat"); }
        }

        public static AppConfig Load(string customPath = null)
        {
            string path = string.IsNullOrEmpty(customPath) ? ConfigFilePath : customPath;
            try
            {
                if (!File.Exists(path))
                {
                    return AppConfig.CreateDefault();
                }

                byte[] encrypted = File.ReadAllBytes(path);
                byte[] decrypted = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);

                using (var ms = new MemoryStream(decrypted))
                {
                    var serializer = new DataContractJsonSerializer(typeof(AppConfig));
                    var cfg = (AppConfig)serializer.ReadObject(ms);
                    return Normalize(cfg);
                }
            }
            catch
            {
                return AppConfig.CreateDefault();
            }
        }

        public static void Save(AppConfig config, string customPath = null)
        {
            string path = string.IsNullOrEmpty(customPath) ? ConfigFilePath : customPath;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var normalized = Normalize(config);
            byte[] jsonBytes;
            using (var ms = new MemoryStream())
            {
                var serializer = new DataContractJsonSerializer(typeof(AppConfig));
                serializer.WriteObject(ms, normalized);
                jsonBytes = ms.ToArray();
            }

            byte[] encrypted = ProtectedData.Protect(jsonBytes, Entropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path, encrypted);
        }

        private static AppConfig Normalize(AppConfig cfg)
        {
            if (cfg == null) return AppConfig.CreateDefault();
            if (string.IsNullOrWhiteSpace(cfg.TargetUrl)) cfg.TargetUrl = "https://your-atrust-server:4430";
            if (cfg.Username == null) cfg.Username = "";
            if (cfg.Password == null) cfg.Password = "";
            if (cfg.PollIntervalMs < 300) cfg.PollIntervalMs = 1000;
            if (cfg.PollIntervalMs > 10000) cfg.PollIntervalMs = 10000;
            if (cfg.CooldownSeconds < 5) cfg.CooldownSeconds = 20;
            if (string.IsNullOrWhiteSpace(cfg.ProcessKeywords))
                cfg.ProcessKeywords = "aTrustTray,aTrustAgent,aTrust,aTrustClient,Sangfor,ECApp,msedgewebview2";
            if (string.IsNullOrWhiteSpace(cfg.TitleKeywords))
                cfg.TitleKeywords = "aTrust,零信任,深信服";
            return cfg;
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AutoStartRegPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AutoStartValueName);
                    return val != null && !string.IsNullOrWhiteSpace(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetAutoStart(bool enabled, string exePath)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AutoStartRegPath, true))
            {
                if (key == null) return;
                if (enabled)
                {
                    key.SetValue(AutoStartValueName, "\"" + exePath + "\"");
                }
                else
                {
                    if (key.GetValue(AutoStartValueName) != null)
                    {
                        key.DeleteValue(AutoStartValueName, false);
                    }
                }
            }
        }
    }
}
