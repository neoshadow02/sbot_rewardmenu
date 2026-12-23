using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public class CPHInline
{
    // =========================================================================
    // PROJECT & UPDATE CONSTANTS
    // =========================================================================
    private const string ScriptVersion = "1.1.1";
    private const string DefaultUpdateChannel = "dev";
    private const string GitHubRepoOwner = "neoshadow02";
    private const string GitHubRepoName = "sbot_rewardmenu";
    private const string GitHubRepoUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName;
    private const string GitHubLatestReleaseUrl = "https://api.github.com/repos/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases/latest";
    private const string GitHubDevCommitUrl = "https://api.github.com/repos/" + GitHubRepoOwner + "/" + GitHubRepoName + "/commits/dev";
    private const string GitHubReleasesFallbackUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases/latest";
    private const string GitHubDevBranchUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/tree/dev";
    private const string GitHubDevCommitsListUrl = "https://api.github.com/repos/" + GitHubRepoOwner + "/" + GitHubRepoName + "/commits?sha=dev&per_page=15";
    private const string GitHubReleasesListUrl = "https://api.github.com/repos/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases?per_page=10";
    private const string GitHubDevCommitsWebUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/commits/dev";
    private const string GitHubReleasesWebUrl = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/releases";
    private const string GitHubReleaseUrlPrefix = "https://github.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/";
    private const string GitHubRawFileUrlTemplate = "https://raw.githubusercontent.com/" + GitHubRepoOwner + "/" + GitHubRepoName + "/{0}/{1}";
    private const bool RequireSha256Verification = true; // Strict supply-chain integrity check against SHA256SUMS
    private const string Sha256SumsFileName = "SHA256SUMS";
    private const int MaxSha256SumsBytes = 64 * 1024;

    private const string LogTag = "[RewardMenu]";
    private const string PluginsRootFolderName = "plugins";
    private const string PluginUpdatesFolderName = "updates";
    private const string PluginDataFolderName = "data";
    private const string PluginBackupsFolderName = "backups";
    private const string PluginSettingsFileName = "settings.json";
    private const string PluginReadmeLinkFileName = "readme.lnk";
    private const string PluginReadmeUrlFallbackFileName = "readme.url";
    private const string GitHubTokenFileName = "github_token.txt";
    private const string GitHubTokenEnvVar = "SBOT_REWARDMENU_GITHUB_TOKEN";

    private const int MaxSettingsBackups = 10;
    private const int UpdateCheckIntervalHours = 24;
    private const int ManualUpdateCooldownSeconds = 15;
    private const int UpdateCheckTimeoutMs = 8000;
    private const int UpdateDownloadTimeoutMs = 15000;
    private const int MaxChatMessageLength = 490;
    private const int MaxReleaseJsonBytes = 512 * 1024;
    private const int MaxChangelogJsonBytes = 512 * 1024;
    private const int MaxImportDownloadBytes = 2 * 1024 * 1024;
    private const int MaxImportDecompressedBytes = 4 * 1024 * 1024;

    // Global variable keys
    private const string GlobalPrefix = "sbot_rewardmenu_";
    private const string VarActiveMenuId = GlobalPrefix + "active_menu";
    private const string VarLastSwitchIso = GlobalPrefix + "last_switch_iso";
    private const string VarLanguage = GlobalPrefix + "language";
    private const string VarScriptVersion = GlobalPrefix + "script_version";
    private const string VarUpdateChannel = GlobalPrefix + "update_channel";
    private const string VarInstalledDevSha = GlobalPrefix + "installed_dev_sha";
    private const string VarLatestDevSha = GlobalPrefix + "latest_dev_sha";
    private const string VarLatestVersion = GlobalPrefix + "latest_version";
    private const string VarUpdateAvailable = GlobalPrefix + "update_available";
    private const string VarLastUpdateCheckIso = GlobalPrefix + "last_update_check_iso";
    private const string VarLastManualUpdateIso = GlobalPrefix + "last_manual_update_iso";

    // Thread-safety locks & runtime state
    private static readonly object StateLock = new object();
    private static readonly object SettingsLock = new object();
    private static readonly object UiLock = new object();
    private static Window ActiveSettingsWindow = null;
    private static RewardMenuSettings CachedSettings = null;
    private static DateTime CachedSettingsWriteUtc = DateTime.MinValue;

    private const int MaxTwitchRewardTitleLength = 45;
    private const int InvisiblePrefixBits = 6; // 2^6 = 64 slots (Twitch max = 50 custom rewards)
    private const char InvisibleZeroChar = '\u200B'; // Zero-Width Space (bit 0)
    private const char InvisibleOneChar = '\u200C';  // Zero-Width Non-Joiner (bit 1)

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly Regex VisibleOrderPrefixRegex = new Regex(@"^\d{2,3}_\s*", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex InvisibleOrderPrefixRegex = new Regex(@"^[\u200B\u200C]+", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictTagNameRegex = new Regex(@"^[vV]?\d+\.\d+(?:\.\d+){0,2}(?:-[0-9A-Za-z.-]+)?$", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictCleanVersionRegex = new Regex(@"^\d+\.\d+(?:\.\d+){0,2}$", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictShaRegex = new Regex(@"^[0-9a-fA-F]{7,64}$", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex StrictFolderRegex = new Regex(@"^(?:\d+\.\d+(?:\.\d+){0,2}|dev-[0-9a-f]{7,12})$", RegexOptions.Compiled, RegexTimeout);

    private static readonly string[] MessageKeys = new string[]
    {
        "rmMsgMenuOpened",
        "rmMsgReturnedMain",
        "rmMsgMenuNotFound",
        "rmMsgPermissionDenied",
        "rmMsgUpdateAvailable",
        "rmMsgUpdateUpToDate",
        "rmMsgUpdateCheckFailed",
        "rmMsgUpdateDenied",
        "rmMsgUpdateDownloadSuccess",
        "rmMsgUpdateDownloadFileOnly",
        "rmMsgUpdateDownloadFailed",
        "rmMsgUpdateDownloadDenied"
    };

    // =========================================================================
    // DATA MODELS
    // =========================================================================
    private class RewardSubmenuConfig
    {
        public string Id { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string EntryRewardTitle { get; set; } = "";
        public string TargetGroups { get; set; } = "";
        public string TargetTitles { get; set; } = "";
        public string ParentMenuId { get; set; } = ""; // empty = main menu
        public bool ShowBackButton { get; set; } = true;
        public bool KeepMainVisible { get; set; } = false;
        public List<string> RewardOrder { get; set; } = new List<string>();
    }

    private class RewardMenuSettings
    {
        public int SchemaVersion { get; set; } = 1;
        public bool Enabled { get; set; } = true;
        public string MainGroups { get; set; } = "Allgemein";
        public string MainTitles { get; set; } = "";
        public string BackButtonTitle { get; set; } = "Zurück";
        public bool OnlyManageOwnedRewards { get; set; } = true;
        public bool OnlyManageKnownGroups { get; set; } = true;
        public bool NotifyChatOnSwitch { get; set; } = false;
        public bool AutoRefundNavigation { get; set; } = false;
        public int AutoReturnTimeoutSec { get; set; } = 0;
        public int EnableDelayMs { get; set; } = 150;
        public string RenamePrefixMode { get; set; } = "numeric"; // "numeric" (01_) or "invisible" (Zero-Width binary)
        public List<string> MainRewardOrder { get; set; } = new List<string>();

        public List<RewardSubmenuConfig> Submenus { get; set; } = new List<RewardSubmenuConfig>();

        public string UpdateChannel { get; set; } = DefaultUpdateChannel;
        public bool CheckForUpdates { get; set; } = true;
        public bool UpdateNotifyChat { get; set; } = true;
        public bool DebugMode { get; set; } = false;

        public string Language { get; set; } = "";
        public Dictionary<string, string> CustomMessages { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static RewardMenuSettings CreateDefaults()
        {
            var s = new RewardMenuSettings();
            s.Submenus.Add(new RewardSubmenuConfig
            {
                Id = "ocarina",
                DisplayName = "🎵 Ocarina",
                EntryRewardTitle = "Spiele Ocarina",
                TargetGroups = "[OCARINA]",
                TargetTitles = "",
                ParentMenuId = "",
                ShowBackButton = true,
                KeepMainVisible = false
            });
            s.Submenus.Add(new RewardSubmenuConfig
            {
                Id = "windwaker",
                DisplayName = "🎼 Wind Waker",
                EntryRewardTitle = "Spiele Taktstock des Windes",
                TargetGroups = "[WINDWAKER]",
                TargetTitles = "",
                ParentMenuId = "",
                ShowBackButton = true,
                KeepMainVisible = false
            });
            s.Normalize();
            return s;
        }

        public RewardMenuSettings Clone()
        {
            string json = JsonConvert.SerializeObject(this);
            RewardMenuSettings copy = JsonConvert.DeserializeObject<RewardMenuSettings>(json) ?? CreateDefaults();
            copy.Normalize();
            return copy;
        }

        public void Normalize()
        {
            SchemaVersion = 1;
            MainGroups = (MainGroups ?? "Allgemein").Trim();
            MainTitles = (MainTitles ?? "").Trim();
            BackButtonTitle = string.IsNullOrWhiteSpace(BackButtonTitle) ? "Zurück" : BackButtonTitle.Trim();
            if (AutoReturnTimeoutSec < 0) AutoReturnTimeoutSec = 0;
            if (AutoReturnTimeoutSec > 3600) AutoReturnTimeoutSec = 3600;
            if (EnableDelayMs < 0) EnableDelayMs = 0;
            if (EnableDelayMs > 2000) EnableDelayMs = 2000;
            RenamePrefixMode = string.Equals((RenamePrefixMode ?? "").Trim(), "invisible", StringComparison.OrdinalIgnoreCase) ? "invisible" : "numeric";
            if (MainRewardOrder == null) MainRewardOrder = new List<string>();
            UpdateChannel = string.Equals((UpdateChannel ?? "").Trim(), "dev", StringComparison.OrdinalIgnoreCase) ? "dev" : "stable";
            Language = string.IsNullOrWhiteSpace(Language) ? "" : Language.Trim().ToLowerInvariant();
            if (Submenus == null) Submenus = new List<RewardSubmenuConfig>();
            for (int i = 0; i < Submenus.Count; i++)
            {
                RewardSubmenuConfig m = Submenus[i];
                if (m == null) continue;
                m.Id = string.IsNullOrWhiteSpace(m.Id) ? ("menu_" + (i + 1)) : m.Id.Trim();
                m.DisplayName = string.IsNullOrWhiteSpace(m.DisplayName) ? m.Id : m.DisplayName.Trim();
                m.EntryRewardTitle = (m.EntryRewardTitle ?? "").Trim();
                m.TargetGroups = (m.TargetGroups ?? "").Trim();
                m.TargetTitles = (m.TargetTitles ?? "").Trim();
                m.ParentMenuId = (m.ParentMenuId ?? "").Trim();
                if (m.RewardOrder == null) m.RewardOrder = new List<string>();
                if (string.Equals(m.ParentMenuId, m.Id, StringComparison.OrdinalIgnoreCase))
                    m.ParentMenuId = "";
            }
            if (CustomMessages == null)
                CustomMessages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            else
                CustomMessages = new Dictionary<string, string>(CustomMessages, StringComparer.OrdinalIgnoreCase);
        }
    }

    private class RewardSnapshot
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Group { get; set; }
        public bool Enabled { get; set; }
        public bool IsOurs { get; set; }
        public int Cost { get; set; }
    }

    private class MenuEvaluationResult
    {
        public string TargetMenuId { get; set; } // "" = main
        public string TargetMenuName { get; set; }
        public List<RewardSnapshot> VisibleRewards { get; set; } = new List<RewardSnapshot>();
        public List<RewardSnapshot> ToEnable { get; set; } = new List<RewardSnapshot>();
        public List<RewardSnapshot> ToDisable { get; set; } = new List<RewardSnapshot>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    private class RewardRenamePlanItem
    {
        public string RewardId { get; set; } = "";
        public string OldTitle { get; set; } = "";
        public string NewTitle { get; set; } = "";
        public int Cost { get; set; }
        public bool IsOurs { get; set; }
        public bool WasTruncated { get; set; }
        public string SkippedReason { get; set; } = "";
    }

    // =========================================================================
    // PUBLIC ENTRY POINTS (STREAMER.BOT ACTIONS)
    // =========================================================================
    public bool Execute()
    {
        return ReturnToMainMenu();
    }

    public bool OpenSettingsGui()
    {
        try
        {
            EnsurePluginDirectoryAndReadmeLink();
            GetLoadedSettings();

            lock (UiLock)
            {
                if (ActiveSettingsWindow != null)
                {
                    Window existing = ActiveSettingsWindow;
                    try
                    {
                        existing.Dispatcher.Invoke(new Action(delegate
                        {
                            if (existing.WindowState == WindowState.Minimized)
                                existing.WindowState = WindowState.Normal;
                            existing.Activate();
                            existing.Topmost = true;
                            existing.Topmost = false;
                            existing.Focus();
                        }));
                    }
                    catch { }
                    return true;
                }
            }

            Thread t = new Thread(RunSettingsGuiThread);
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} Could not open Settings GUI: {SanitizeLogText(ex.Message)}");
        }
        return true;
    }

    // Bind directly to Twitch -> Channel Reward Redemption trigger!
    private bool IsDebugModeEnabled()
    {
        try
        {
            RewardMenuSettings s = GetLoadedSettings();
            return s != null && s.DebugMode;
        }
        catch { return false; }
    }

    private void LogDebug(string message)
    {
        if (string.IsNullOrEmpty(message) || !IsDebugModeEnabled()) return;
        try { CPH.LogInfo($"{LogTag} [DEBUG] {SanitizeLogText(message)}"); } catch { }
    }

    // Automatically detects Back button or any configured Submenu EntryRewardTitle.
    public bool HandleRewardRedemption()
    {
        try
        {
            RewardMenuSettings s = GetLoadedSettings();
            if (!s.Enabled)
            {
                LogDebug("HandleRewardRedemption skipped: plugin disabled.");
                return true;
            }

            string rewardTitle = GetArgString("rewardName");
            if (string.IsNullOrEmpty(rewardTitle))
                rewardTitle = GetArgString("rewardTitle");
            if (string.IsNullOrEmpty(rewardTitle))
            {
                LogDebug("HandleRewardRedemption skipped: no rewardName/rewardTitle arg present.");
                return true;
            }

            LogDebug($"HandleRewardRedemption: rewardTitle='{rewardTitle}', submenus={s.Submenus.Count}");
            string lang = GetStoredLanguageFast();

            // 1. Check Back Button
            if (!string.IsNullOrEmpty(s.BackButtonTitle) &&
                RewardTitlesMatch(rewardTitle, s.BackButtonTitle))
            {
                string currentMenuId = GetGlobalStringRaw(VarActiveMenuId);
                RewardSubmenuConfig currentSub = FindSubmenuById(s, currentMenuId);
                string parentId = currentSub != null ? (currentSub.ParentMenuId ?? "") : "";

                LogDebug($"Matched BackButton '{s.BackButtonTitle}': currentMenu='{currentMenuId}' -> parent='{parentId}'");
                ApplyMenuTransition(s, parentId, dryRun: false, out MenuEvaluationResult eval);
                TryRefundCurrentRedemptionIfConfigured(s);

                if (s.NotifyChatOnSwitch)
                {
                    string msgKey = string.IsNullOrEmpty(parentId) ? "rmMsgReturnedMain" : "rmMsgMenuOpened";
                    SafeSendMessage(Msg(msgKey, lang).Replace("%menu%", eval.TargetMenuName));
                }
                return true;
            }

            // 2. Check Submenu Entry Rewards
            for (int i = 0; i < s.Submenus.Count; i++)
            {
                RewardSubmenuConfig sub = s.Submenus[i];
                if (sub != null && !string.IsNullOrEmpty(sub.EntryRewardTitle) &&
                    RewardTitlesMatch(rewardTitle, sub.EntryRewardTitle))
                {
                    LogDebug($"Matched Submenu '{sub.Id}' ('{sub.DisplayName}') via reward '{rewardTitle}'.");
                    ApplyMenuTransition(s, sub.Id, dryRun: false, out MenuEvaluationResult eval);
                    TryRefundCurrentRedemptionIfConfigured(s);

                    if (s.NotifyChatOnSwitch)
                        SafeSendMessage(Msg("rmMsgMenuOpened", lang).Replace("%menu%", eval.TargetMenuName));
                    return true;
                }
            }
            LogDebug($"HandleRewardRedemption: reward '{rewardTitle}' did not match BackButton or any Submenu.");
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} Error in HandleRewardRedemption: {SanitizeLogText(ex.Message)}");
        }
        return true;
    }

    // Call from any Action with argument 'menuId' (empty = main menu)
    public bool OpenMenuById()
    {
        try
        {
            RewardMenuSettings s = GetLoadedSettings();
            if (!s.Enabled)
            {
                LogDebug("OpenMenuById skipped: plugin disabled.");
                return true;
            }
            string menuId = GetArgString("menuId");
            LogDebug($"OpenMenuById: menuId='{menuId}'");
            string lang = GetStoredLanguageFast();

            if (!string.IsNullOrEmpty(menuId) && FindSubmenuById(s, menuId) == null)
            {
                CPH.LogWarn($"{LogTag} Menu '{SanitizeLogText(menuId)}' not found.");
                if (s.NotifyChatOnSwitch)
                    SafeSendMessage(Msg("rmMsgMenuNotFound", lang).Replace("%menu%", menuId));
                return true;
            }

            ApplyMenuTransition(s, menuId, dryRun: false, out MenuEvaluationResult eval);
            LogDebug($"OpenMenuById transitioned to '{eval.TargetMenuName}' (enabled={(eval.ToEnable != null ? eval.ToEnable.Count : 0)}, disabled={(eval.ToDisable != null ? eval.ToDisable.Count : 0)}).");
            if (s.NotifyChatOnSwitch)
            {
                string key = string.IsNullOrEmpty(menuId) ? "rmMsgReturnedMain" : "rmMsgMenuOpened";
                SafeSendMessage(Msg(key, lang).Replace("%menu%", eval.TargetMenuName));
            }
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} Error in OpenMenuById: {SanitizeLogText(ex.Message)}");
        }
        return true;
    }

    public bool ReturnToMainMenu()
    {
        try
        {
            EnsurePluginDirectoryAndReadmeLink();
            RewardMenuSettings s = GetLoadedSettings();
            if (!s.Enabled) return true;

            ApplyMenuTransition(s, "", dryRun: false, out MenuEvaluationResult eval);
            CPH.LogInfo($"{LogTag} Switched to Main Menu (enabled: {eval.ToEnable.Count}, disabled: {eval.ToDisable.Count}).");
            TryRunScheduledUpdateCheck(GetStoredLanguageFast());
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} Error in ReturnToMainMenu: {SanitizeLogText(ex.Message)}");
        }
        return true;
    }

    // =========================================================================
    // CORE REWARD ENGINE & SIMULATOR EVALUATION
    // =========================================================================
    private List<RewardSnapshot> LoadLiveStreamerBotRewards(out string loadError)
    {
        loadError = "";
        var list = new List<RewardSnapshot>();
        try
        {
            var rawRewards = CPH.TwitchGetRewards();
            if (rawRewards == null)
            {
                loadError = "CPH.TwitchGetRewards() gab null zurück (ist Twitch in Streamer.bot verbunden?).";
                return list;
            }

            foreach (var r in rawRewards)
            {
                if (r == null) continue;
                list.Add(new RewardSnapshot
                {
                    Id = r.Id ?? "",
                    Title = (r.Title ?? "").Trim(),
                    Group = (r.Group ?? "").Trim(),
                    Enabled = r.Enabled,
                    IsOurs = r.IsOurs,
                    Cost = r.Cost
                });
            }
        }
        catch (Exception ex)
        {
            loadError = SanitizeLogText(ex.Message);
            CPH.LogWarn($"{LogTag} Could not query Twitch rewards: {loadError}");
        }
        return list;
    }

    private RewardSubmenuConfig FindSubmenuById(RewardMenuSettings s, string menuId)
    {
        if (s == null || s.Submenus == null || string.IsNullOrWhiteSpace(menuId)) return null;
        for (int i = 0; i < s.Submenus.Count; i++)
        {
            if (s.Submenus[i] != null && string.Equals(s.Submenus[i].Id, menuId.Trim(), StringComparison.OrdinalIgnoreCase))
                return s.Submenus[i];
        }
        return null;
    }

    private List<string> SplitCsv(string raw)
    {
        var res = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return res;
        string[] parts = raw.Split(new char[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            string p = parts[i].Trim();
            if (p.Length > 0 && !ContainsIgnoreCase(res, p))
                res.Add(p);
        }
        return res;
    }

    private bool ContainsIgnoreCase(List<string> list, string val)
    {
        if (list == null || string.IsNullOrEmpty(val)) return false;
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], val, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string StripOrderPrefix(string title)
    {
        if (string.IsNullOrEmpty(title)) return "";
        string cur = title.Trim();
        for (int pass = 0; pass < 4; pass++)
        {
            string before = cur;
            cur = InvisibleOrderPrefixRegex.Replace(cur, "").TrimStart();
            cur = VisibleOrderPrefixRegex.Replace(cur, "").TrimStart();
            if (string.Equals(cur, before, StringComparison.Ordinal))
                break;
        }
        return string.IsNullOrEmpty(cur) ? title.Trim() : cur;
    }

    private static bool HasOrderPrefix(string title)
    {
        if (string.IsNullOrEmpty(title)) return false;
        string trimmed = title.Trim();
        return InvisibleOrderPrefixRegex.IsMatch(trimmed) || VisibleOrderPrefixRegex.IsMatch(trimmed);
    }

    private static bool RewardTitlesMatch(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        if (string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;
        return string.Equals(StripOrderPrefix(a), StripOrderPrefix(b), StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsTitleMatch(List<string> list, string title)
    {
        if (list == null || string.IsNullOrEmpty(title)) return false;
        for (int i = 0; i < list.Count; i++)
        {
            if (RewardTitlesMatch(list[i], title))
                return true;
        }
        return false;
    }

    private static string BuildOrderPrefix(int oneBasedIndex, string prefixMode)
    {
        int clamped = Math.Max(1, oneBasedIndex);
        if (string.Equals(prefixMode, "invisible", StringComparison.OrdinalIgnoreCase))
        {
            int maxSlot = (1 << InvisiblePrefixBits) - 1; // 63
            int val = Math.Min(maxSlot, clamped);
            char[] bits = new char[InvisiblePrefixBits];
            for (int b = 0; b < InvisiblePrefixBits; b++)
            {
                int shift = InvisiblePrefixBits - 1 - b;
                bits[b] = ((val >> shift) & 1) == 1 ? InvisibleOneChar : InvisibleZeroChar;
            }
            return new string(bits);
        }
        return clamped.ToString("D2", CultureInfo.InvariantCulture) + "_";
    }

    private static string TruncateSafeUnicode(string text, int maxLen)
    {
        if (string.IsNullOrEmpty(text) || maxLen <= 0) return "";
        if (text.Length <= maxLen) return text;
        int len = maxLen;
        if (len > 0 && char.IsHighSurrogate(text[len - 1]))
            len--;
        return text.Substring(0, Math.Max(0, len));
    }

    private static string FormatOrderedTitle(int oneBasedIndex, string currentTitle, string prefixMode, out bool wasTruncated)
    {
        wasTruncated = false;
        string baseTitle = StripOrderPrefix(currentTitle);
        string prefix = BuildOrderPrefix(oneBasedIndex, prefixMode);
        int maxBaseLen = MaxTwitchRewardTitleLength - prefix.Length;
        if (maxBaseLen < 1) maxBaseLen = 1;
        if (baseTitle.Length > maxBaseLen)
        {
            baseTitle = TruncateSafeUnicode(baseTitle, maxBaseLen).TrimEnd();
            wasTruncated = true;
        }
        return prefix + baseTitle;
    }

    private static string FormatTitleForLog(string title)
    {
        if (string.IsNullOrEmpty(title)) return "";
        Match m = InvisibleOrderPrefixRegex.Match(title);
        if (m.Success && m.Length > 0)
        {
            int decoded = 0;
            for (int i = 0; i < m.Length; i++)
            {
                decoded = (decoded << 1) | (title[i] == InvisibleOneChar ? 1 : 0);
            }
            return "[ZW#" + decoded.ToString("D2", CultureInfo.InvariantCulture) + "]" + title.Substring(m.Length);
        }
        return title;
    }

    private bool MatchesAnyGroupOrTitle(RewardSnapshot r, List<string> groups, List<string> titles)
    {
        if (r == null) return false;
        if (!string.IsNullOrEmpty(r.Group) && ContainsIgnoreCase(groups, r.Group))
            return true;
        if (!string.IsNullOrEmpty(r.Title) && ContainsTitleMatch(titles, r.Title))
            return true;
        return false;
    }

    private MenuEvaluationResult EvaluateMenuState(RewardMenuSettings s, string targetMenuId, List<RewardSnapshot> rewards)
    {
        var eval = new MenuEvaluationResult
        {
            TargetMenuId = (targetMenuId ?? "").Trim(),
            TargetMenuName = "🏠 Hauptmenü"
        };

        RewardSubmenuConfig targetSub = FindSubmenuById(s, eval.TargetMenuId);
        if (targetSub != null)
        {
            eval.TargetMenuId = targetSub.Id;
            eval.TargetMenuName = targetSub.DisplayName;
        }
        else
        {
            eval.TargetMenuId = "";
        }

        List<string> mainGroups = SplitCsv(s.MainGroups);
        List<string> mainTitles = SplitCsv(s.MainTitles);
        string backTitle = (s.BackButtonTitle ?? "").Trim();

        // Collect all known groups & titles across main + all submenus (so unmanaged rewards remain untouched)
        var allKnownGroups = new List<string>(mainGroups);
        var allKnownTitles = new List<string>(mainTitles);
        if (!string.IsNullOrEmpty(backTitle) && !ContainsIgnoreCase(allKnownTitles, backTitle))
            allKnownTitles.Add(backTitle);

        for (int i = 0; i < s.Submenus.Count; i++)
        {
            RewardSubmenuConfig sub = s.Submenus[i];
            if (sub == null) continue;
            List<string> sg = SplitCsv(sub.TargetGroups);
            for (int j = 0; j < sg.Count; j++)
                if (!ContainsIgnoreCase(allKnownGroups, sg[j])) allKnownGroups.Add(sg[j]);
            List<string> st = SplitCsv(sub.TargetTitles);
            for (int j = 0; j < st.Count; j++)
                if (!ContainsIgnoreCase(allKnownTitles, st[j])) allKnownTitles.Add(st[j]);
            if (!string.IsNullOrEmpty(sub.EntryRewardTitle) && !ContainsIgnoreCase(allKnownTitles, sub.EntryRewardTitle))
                allKnownTitles.Add(sub.EntryRewardTitle);
        }

        List<string> activeGroups = new List<string>();
        List<string> activeTitles = new List<string>();

        if (targetSub == null)
        {
            // Main Menu: show main groups + main titles + top-level submenu entry rewards
            activeGroups.AddRange(mainGroups);
            activeTitles.AddRange(mainTitles);
            for (int i = 0; i < s.Submenus.Count; i++)
            {
                RewardSubmenuConfig sub = s.Submenus[i];
                if (sub != null && string.IsNullOrEmpty(sub.ParentMenuId) && !string.IsNullOrEmpty(sub.EntryRewardTitle))
                {
                    if (!ContainsIgnoreCase(activeTitles, sub.EntryRewardTitle))
                        activeTitles.Add(sub.EntryRewardTitle);
                }
            }
        }
        else
        {
            // Submenu: show target groups/titles + child submenu entry rewards + optional back button & main
            activeGroups.AddRange(SplitCsv(targetSub.TargetGroups));
            activeTitles.AddRange(SplitCsv(targetSub.TargetTitles));
            if (targetSub.KeepMainVisible)
            {
                activeGroups.AddRange(mainGroups);
                activeTitles.AddRange(mainTitles);
            }
            if (targetSub.ShowBackButton && !string.IsNullOrEmpty(backTitle))
                activeTitles.Add(backTitle);

            for (int i = 0; i < s.Submenus.Count; i++)
            {
                RewardSubmenuConfig child = s.Submenus[i];
                if (child != null && string.Equals(child.ParentMenuId, targetSub.Id, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(child.EntryRewardTitle))
                {
                    if (!ContainsIgnoreCase(activeTitles, child.EntryRewardTitle))
                        activeTitles.Add(child.EntryRewardTitle);
                }
            }
        }

        for (int i = 0; i < rewards.Count; i++)
        {
            RewardSnapshot r = rewards[i];
            if (r == null) continue;

            bool isKnown = MatchesAnyGroupOrTitle(r, allKnownGroups, allKnownTitles);
            if (s.OnlyManageKnownGroups && !isKnown)
                continue;

            bool shouldBeVisible = MatchesAnyGroupOrTitle(r, activeGroups, activeTitles);
            if (shouldBeVisible)
                eval.VisibleRewards.Add(r);

            if (s.OnlyManageOwnedRewards && !r.IsOurs)
            {
                if (shouldBeVisible != r.Enabled)
                    eval.Warnings.Add("'" + r.Title + "' gehört nicht Streamer.bot (IsOurs=false) — kann nicht automatisch umgeschaltet werden.");
                continue;
            }

            if (shouldBeVisible && !r.Enabled)
                eval.ToEnable.Add(r);
            else if (!shouldBeVisible && r.Enabled)
                eval.ToDisable.Add(r);
        }

        List<string> configuredOrder = targetSub != null ? targetSub.RewardOrder : s.MainRewardOrder;
        eval.VisibleRewards = ApplyConfiguredOrder(eval.VisibleRewards, configuredOrder);
        eval.ToEnable = ApplyConfiguredOrder(eval.ToEnable, configuredOrder);

        return eval;
    }

    private static List<RewardSnapshot> ApplyConfiguredOrder(List<RewardSnapshot> items, List<string> order)
    {
        if (items == null || items.Count <= 1)
            return items;

        var entries = new List<Tuple<int, int, int, RewardSnapshot>>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            RewardSnapshot r = items[i];
            int cost = r != null ? r.Cost : int.MaxValue;
            int rank = int.MaxValue;
            if (order != null && order.Count > 0 && r != null && !string.IsNullOrEmpty(r.Title))
            {
                for (int oi = 0; oi < order.Count; oi++)
                {
                    if (RewardTitlesMatch(order[oi], r.Title))
                    {
                        rank = oi;
                        break;
                    }
                }
            }
            entries.Add(Tuple.Create(cost, rank, i, r));
        }

        // Primary: Twitch always sorts by Cost ascending.
        // Secondary (same Cost): user-defined RewardOrder rank.
        // Tertiary: original stable index.
        entries.Sort(delegate (Tuple<int, int, int, RewardSnapshot> a, Tuple<int, int, int, RewardSnapshot> b)
        {
            int c = a.Item1.CompareTo(b.Item1);
            if (c != 0) return c;
            c = a.Item2.CompareTo(b.Item2);
            if (c != 0) return c;
            return a.Item3.CompareTo(b.Item3);
        });

        var result = new List<RewardSnapshot>(items.Count);
        for (int i = 0; i < entries.Count; i++)
            result.Add(entries[i].Item4);
        return result;
    }

    private bool ApplyMenuTransition(RewardMenuSettings s, string targetMenuId, bool dryRun, out MenuEvaluationResult eval, bool forceReorder = false)
    {
        List<RewardSnapshot> rewards = LoadLiveStreamerBotRewards(out string loadErr);
        eval = EvaluateMenuState(s, targetMenuId, rewards);
        if (!string.IsNullOrEmpty(loadErr))
            eval.Warnings.Add(loadErr);

        // Ensure same-cost groups with a custom RewardOrder are disabled & re-enabled
        // in exact configured order when forceReorder is requested or when a group is partially active.
        RewardSubmenuConfig targetSub = FindSubmenuById(s, eval.TargetMenuId);
        List<string> configuredOrder = targetSub != null ? targetSub.RewardOrder : (s != null ? s.MainRewardOrder : null);
        if (configuredOrder != null && configuredOrder.Count > 0 && eval.VisibleRewards.Count > 1)
        {
            var costGroups = new Dictionary<int, List<RewardSnapshot>>();
            for (int i = 0; i < eval.VisibleRewards.Count; i++)
            {
                RewardSnapshot r = eval.VisibleRewards[i];
                if (r == null) continue;
                if (s != null && s.OnlyManageOwnedRewards && !r.IsOurs) continue;
                if (!costGroups.TryGetValue(r.Cost, out List<RewardSnapshot> grp))
                {
                    grp = new List<RewardSnapshot>();
                    costGroups[r.Cost] = grp;
                }
                grp.Add(r);
            }

            bool addedAny = false;
            foreach (KeyValuePair<int, List<RewardSnapshot>> kv in costGroups)
            {
                List<RewardSnapshot> grp = kv.Value;
                if (grp.Count <= 1) continue;

                bool hasOrderedItem = false;
                bool hasEnabled = false;
                bool hasDisabled = false;
                for (int i = 0; i < grp.Count; i++)
                {
                    if (ContainsTitleMatch(configuredOrder, grp[i].Title)) hasOrderedItem = true;
                    if (grp[i].Enabled) hasEnabled = true;
                    else hasDisabled = true;
                }

                if (!hasOrderedItem) continue;
                if (!forceReorder && !(hasEnabled && hasDisabled)) continue;

                for (int i = 0; i < grp.Count; i++)
                {
                    RewardSnapshot r = grp[i];
                    if (r.Enabled && !ContainsRewardById(eval.ToDisable, r.Id))
                    {
                        eval.ToDisable.Add(r);
                        addedAny = true;
                    }
                    if (!ContainsRewardById(eval.ToEnable, r.Id))
                    {
                        eval.ToEnable.Add(r);
                        addedAny = true;
                    }
                }
            }

            if (addedAny)
                eval.ToEnable = ApplyConfiguredOrder(eval.ToEnable, configuredOrder);
        }

        if (dryRun)
            return true;

        int delayMs = s != null ? Math.Max(0, Math.Min(2000, s.EnableDelayMs)) : 150;

        lock (StateLock)
        {
            for (int i = 0; i < eval.ToDisable.Count; i++)
            {
                try { CPH.DisableReward(eval.ToDisable[i].Id); }
                catch (Exception ex) { eval.Warnings.Add("Disable '" + eval.ToDisable[i].Title + "': " + SanitizeLogText(ex.Message)); }
            }

            if (eval.ToDisable.Count > 0 && eval.ToEnable.Count > 0 && delayMs > 0)
            {
                Thread.Sleep(delayMs);
            }

            for (int i = 0; i < eval.ToEnable.Count; i++)
            {
                try { CPH.EnableReward(eval.ToEnable[i].Id); }
                catch (Exception ex) { eval.Warnings.Add("Enable '" + eval.ToEnable[i].Title + "': " + SanitizeLogText(ex.Message)); }
                if (delayMs > 0 && i < eval.ToEnable.Count - 1)
                {
                    Thread.Sleep(delayMs);
                }
            }

            CPH.SetGlobalVar(VarActiveMenuId, eval.TargetMenuId, true);
            CPH.SetGlobalVar(VarLastSwitchIso, GetUtcNow().ToString("o", CultureInfo.InvariantCulture), true);
        }

        return true;
    }

    private static bool ContainsRewardById(List<RewardSnapshot> list, string rewardId)
    {
        if (list == null || string.IsNullOrEmpty(rewardId)) return false;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] != null && string.Equals(list[i].Id, rewardId, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private List<RewardRenamePlanItem> BuildMenuRenamePlan(RewardMenuSettings s, string targetMenuId, List<RewardSnapshot> allRewards, bool stripOnly, out MenuEvaluationResult eval)
    {
        eval = EvaluateMenuState(s, targetMenuId, allRewards ?? new List<RewardSnapshot>());
        var plan = new List<RewardRenamePlanItem>();
        if (eval == null || eval.VisibleRewards == null || eval.VisibleRewards.Count == 0)
            return plan;

        string mode = s != null ? s.RenamePrefixMode : "numeric";
        var visibleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < eval.VisibleRewards.Count; i++)
        {
            if (eval.VisibleRewards[i] != null && !string.IsNullOrEmpty(eval.VisibleRewards[i].Id))
                visibleIds.Add(eval.VisibleRewards[i].Id);
        }

        // Titles owned by rewards NOT part of this rename batch (cannot be freed during batch)
        var lockedTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (allRewards != null)
        {
            for (int i = 0; i < allRewards.Count; i++)
            {
                RewardSnapshot r = allRewards[i];
                if (r == null || string.IsNullOrEmpty(r.Title)) continue;
                if (!visibleIds.Contains(r.Id ?? ""))
                    lockedTitles.Add(r.Title);
            }
        }

        var reservedTargetTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < eval.VisibleRewards.Count; i++)
        {
            RewardSnapshot r = eval.VisibleRewards[i];
            if (r == null) continue;

            bool truncated = false;
            string oldTitle = r.Title ?? "";
            string newTitle = stripOnly
                ? StripOrderPrefix(oldTitle)
                : FormatOrderedTitle(i + 1, oldTitle, mode, out truncated);

            var item = new RewardRenamePlanItem
            {
                RewardId = r.Id ?? "",
                OldTitle = oldTitle,
                NewTitle = newTitle,
                Cost = r.Cost,
                IsOurs = r.IsOurs,
                WasTruncated = truncated
            };

            if (string.IsNullOrEmpty(item.RewardId))
            {
                item.SkippedReason = "Keine Reward-ID vorhanden";
            }
            else if (!r.IsOurs)
            {
                item.SkippedReason = "Externer Reward (IsOurs=false) — Twitch erlaubt Umbenennen nur für Streamer.bot-Rewards";
                if (!string.IsNullOrEmpty(oldTitle))
                    reservedTargetTitles.Add(oldTitle);
            }
            else if (string.Equals(oldTitle, newTitle, StringComparison.Ordinal))
            {
                item.SkippedReason = "Unverändert";
                if (!string.IsNullOrEmpty(newTitle))
                    reservedTargetTitles.Add(newTitle);
            }
            else if (string.IsNullOrWhiteSpace(newTitle))
            {
                item.SkippedReason = "Ziel-Titel wäre leer";
            }
            else if (lockedTitles.Contains(newTitle) || reservedTargetTitles.Contains(newTitle))
            {
                item.SkippedReason = "Titel-Kollision mit anderem Reward";
                if (!string.IsNullOrEmpty(oldTitle))
                    reservedTargetTitles.Add(oldTitle);
            }
            else
            {
                reservedTargetTitles.Add(newTitle);
            }

            plan.Add(item);
        }

        return plan;
    }

    private void ExecuteRewardRenamePlan(List<RewardRenamePlanItem> plan, int delayMs, out int renamedCount, out int skippedCount, out int errorCount, out List<string> logLines)
    {
        renamedCount = 0;
        skippedCount = 0;
        errorCount = 0;
        logLines = new List<string>();
        if (plan == null || plan.Count == 0) return;

        int safeDelay = Math.Max(100, Math.Min(2000, delayMs));
        var activeItems = new List<RewardRenamePlanItem>();
        for (int i = 0; i < plan.Count; i++)
        {
            RewardRenamePlanItem item = plan[i];
            if (item == null) continue;
            if (!string.IsNullOrEmpty(item.SkippedReason))
            {
                skippedCount++;
                if (!string.Equals(item.SkippedReason, "Unverändert", StringComparison.Ordinal))
                    logLines.Add("  ⚠️ Übersprungen: " + FormatTitleForLog(item.OldTitle) + " — " + item.SkippedReason);
            }
            else
            {
                activeItems.Add(item);
            }
        }

        lock (StateLock)
        {
            for (int i = 0; i < activeItems.Count; i++)
            {
                RewardRenamePlanItem item = activeItems[i];
                try
                {
                    CPH.UpdateRewardTitle(item.RewardId, item.NewTitle);
                    renamedCount++;
                    string truncNote = item.WasTruncated ? " [auf 45 Zeichen gekürzt]" : "";
                    logLines.Add("  ✅ " + FormatTitleForLog(item.OldTitle) + " → " + FormatTitleForLog(item.NewTitle) + truncNote + " (ID unverändert)");
                    CPH.LogInfo($"{LogTag} Renamed reward ({item.RewardId}): '{SanitizeLogText(FormatTitleForLog(item.OldTitle))}' -> '{SanitizeLogText(FormatTitleForLog(item.NewTitle))}'");
                }
                catch (Exception ex)
                {
                    errorCount++;
                    string errMsg = SanitizeLogText(ex.Message);
                    logLines.Add("  ❌ Fehler bei " + FormatTitleForLog(item.OldTitle) + ": " + errMsg);
                    CPH.LogError($"{LogTag} UpdateRewardTitle failed for '{SanitizeLogText(FormatTitleForLog(item.OldTitle))}' ({item.RewardId}): {errMsg}");
                }

                if (safeDelay > 0 && i < activeItems.Count - 1)
                    Thread.Sleep(safeDelay);
            }
        }
    }

    private void TryRefundCurrentRedemptionIfConfigured(RewardMenuSettings s)
    {
        if (s == null || !s.AutoRefundNavigation) return;
        string rewardId = GetArgString("rewardId");
        string redemptionId = GetArgString("redemptionId");
        if (string.IsNullOrEmpty(rewardId) || string.IsNullOrEmpty(redemptionId)) return;
        try { CPH.TwitchRedemptionCancel(rewardId, redemptionId); }
        catch { }
    }

    // =========================================================================
    // DUAL-CHANNEL GITHUB UPDATER (!rmUpdate / !rmGetUpdate)
    // =========================================================================
    private class UpdateCheckResult
    {
        public bool Success { get; set; }
        public string Channel { get; set; }
        public bool UpdateAvailable { get; set; }
        public string DisplayVersion { get; set; }
        public string FolderName { get; set; }
        public string TagOrRef { get; set; }
        public string RemoteSha { get; set; }
        public string ReleaseUrl { get; set; }
        public string ErrorMessage { get; set; }
    }

    private class UpdateDownloadResult
    {
        public bool Success { get; set; }
        public bool UpToDate { get; set; }
        public bool CopiedToClipboard { get; set; }
        public string Channel { get; set; }
        public string DisplayVersion { get; set; }
        public string FilePath { get; set; }
        public string ReleaseUrl { get; set; }
        public string ErrorMessage { get; set; }
    }

    public bool CheckForUpdate()
    {
        try
        {
            EnsurePluginDirectoryAndReadmeLink();
            RewardMenuSettings s = GetLoadedSettings();
            if (!s.CheckForUpdates) return true;
            RunUpdateCheck(GetStoredLanguageFast(), isManualCommand: false);
        }
        catch (Exception ex) { CPH.LogError($"{LogTag} CheckForUpdate error: {SanitizeLogText(ex.Message)}"); }
        return true;
    }

    public bool CheckUpdateManual()
    {
        try
        {
            string lang = GetStoredLanguageFast();
            if (!HasBroadcasterPermission(out string userName))
            {
                SafeSendMessage(Msg("rmMsgUpdateDenied", lang).Replace("%user%", SanitizeUserName(userName)));
                return true;
            }
            if (IsManualUpdateRateLimited()) return true;
            CPH.SetGlobalVar(VarLastManualUpdateIso, GetUtcNow().ToString("o", CultureInfo.InvariantCulture), true);
            RunUpdateCheck(lang, isManualCommand: true);
        }
        catch (Exception ex) { CPH.LogError($"{LogTag} CheckUpdateManual error: {SanitizeLogText(ex.Message)}"); }
        return true;
    }

    public bool DownloadUpdate()
    {
        try
        {
            string lang = GetStoredLanguageFast();
            if (!HasBroadcasterPermission(out string userName))
            {
                SafeSendMessage(Msg("rmMsgUpdateDownloadDenied", lang).Replace("%user%", SanitizeUserName(userName)));
                return true;
            }

            string rawInput = GetArgString("rawInput").ToLowerInvariant();
            bool force = rawInput.Contains("force");
            bool full = rawInput.Contains("full");
            string overrideCh = rawInput.Contains("stable") || rawInput.Contains("rollback") ? "stable" : (rawInput.Contains("dev") ? "dev" : null);
            bool allowDowngrade = string.Equals(overrideCh, "stable", StringComparison.OrdinalIgnoreCase);

            UpdateDownloadResult dl = PerformUpdateDownload(force, full, overrideCh, allowDowngrade);
            if (dl.UpToDate)
            {
                SafeSendMessage(Msg("rmMsgUpdateUpToDate", lang)
                    .Replace("%currentVersion%", ScriptVersion)
                    .Replace("%latestVersion%", dl.DisplayVersion)
                    .Replace("%url%", dl.ReleaseUrl ?? GitHubReleasesFallbackUrl));
                return true;
            }
            if (!dl.Success)
            {
                SafeSendMessage(Msg("rmMsgUpdateDownloadFailed", lang)
                    .Replace("%latestVersion%", dl.DisplayVersion ?? ScriptVersion)
                    .Replace("%currentVersion%", ScriptVersion));
                return true;
            }

            string key = dl.CopiedToClipboard ? "rmMsgUpdateDownloadSuccess" : "rmMsgUpdateDownloadFileOnly";
            SafeSendMessage(Msg(key, lang)
                .Replace("%latestVersion%", dl.DisplayVersion)
                .Replace("%currentVersion%", ScriptVersion)
                .Replace("%filePath%", FormatChatSafePath(dl.FilePath, false))
                .Replace("%url%", dl.ReleaseUrl ?? GitHubReleasesFallbackUrl));
        }
        catch (Exception ex) { CPH.LogError($"{LogTag} DownloadUpdate error: {SanitizeLogText(ex.Message)}"); }
        return true;
    }

    private string GetEffectiveUpdateChannel(string overrideChannel = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideChannel))
            return string.Equals(overrideChannel.Trim(), "stable", StringComparison.OrdinalIgnoreCase) ? "stable" : "dev";
        RewardMenuSettings s = GetLoadedSettings();
        return s != null && string.Equals(s.UpdateChannel, "stable", StringComparison.OrdinalIgnoreCase) ? "stable" : DefaultUpdateChannel;
    }

    private UpdateCheckResult PerformUpdateCheck(string overrideChannel = null)
    {
        string channel = GetEffectiveUpdateChannel(overrideChannel);
        var res = new UpdateCheckResult
        {
            Success = false,
            Channel = channel,
            ReleaseUrl = channel == "dev" ? GitHubDevBranchUrl : GitHubReleasesFallbackUrl
        };

        try
        {
            CPH.SetGlobalVar(VarScriptVersion, ScriptVersion, true);
            CPH.SetGlobalVar(VarUpdateChannel, channel, true);
            CPH.SetGlobalVar(VarLastUpdateCheckIso, GetUtcNow().ToString("o", CultureInfo.InvariantCulture), true);

            if (channel == "dev")
            {
                string json = FetchLatestReleaseJson(GitHubDevCommitUrl, UpdateCheckTimeoutMs);
                if (string.IsNullOrEmpty(json))
                {
                    res.ErrorMessage = "GitHub Dev-Branch nicht erreichbar (bei privatem Repo: data\\github_token.txt prüfen!).";
                    return res;
                }
                JObject obj = JObject.Parse(json);
                string fullSha = obj["sha"] != null ? obj["sha"].ToString().Trim() : "";
                if (string.IsNullOrEmpty(fullSha) || !StrictShaRegex.IsMatch(fullSha))
                {
                    res.ErrorMessage = "Ungültige Dev-Commit-SHA.";
                    return res;
                }
                string shortSha = fullSha.Substring(0, 7).ToLowerInvariant();
                string htmlUrl = ValidateReleaseUrl(obj["html_url"] != null ? obj["html_url"].ToString().Trim() : "");
                if (htmlUrl == GitHubReleasesFallbackUrl) htmlUrl = GitHubDevBranchUrl;

                string installedSha = GetGlobalStringRaw(VarInstalledDevSha).Trim().ToLowerInvariant();
                if (installedSha.StartsWith("dev-", StringComparison.Ordinal)) installedSha = installedSha.Substring(4).Trim();
                installedSha = ResolveInstalledDevShaWithFolderFallback(installedSha);
                bool avail = string.IsNullOrEmpty(installedSha) || !installedSha.StartsWith(shortSha, StringComparison.OrdinalIgnoreCase);

                CPH.SetGlobalVar(VarLatestDevSha, shortSha, true);
                CPH.SetGlobalVar(VarLatestVersion, "dev-" + shortSha, true);
                CPH.SetGlobalVar(VarUpdateAvailable, avail ? "true" : "false", true);

                res.Success = true;
                res.UpdateAvailable = avail;
                res.DisplayVersion = ScriptVersion + " (" + shortSha + ")";
                res.FolderName = "dev-" + shortSha;
                res.TagOrRef = "dev";
                res.RemoteSha = shortSha;
                res.ReleaseUrl = htmlUrl;
                return res;
            }
            else
            {
                string json = FetchLatestReleaseJson(GitHubLatestReleaseUrl, UpdateCheckTimeoutMs);
                if (string.IsNullOrEmpty(json))
                {
                    res.ErrorMessage = "GitHub Latest-Release nicht erreichbar (bei privatem Repo: data\\github_token.txt prüfen!).";
                    return res;
                }
                JObject obj = JObject.Parse(json);
                string tagName = obj["tag_name"] != null ? obj["tag_name"].ToString().Trim() : "";
                string releaseUrl = ValidateReleaseUrl(obj["html_url"] != null ? obj["html_url"].ToString().Trim() : "");
                string cleanLatest = NormalizeVersionString(tagName);
                if (!StrictTagNameRegex.IsMatch(tagName) || !StrictCleanVersionRegex.IsMatch(cleanLatest))
                {
                    res.ErrorMessage = "Ungültiges Release-Tag.";
                    return res;
                }
                bool avail = IsNewerVersion(ScriptVersion, cleanLatest);
                CPH.SetGlobalVar(VarLatestVersion, cleanLatest, true);
                CPH.SetGlobalVar(VarUpdateAvailable, avail ? "true" : "false", true);

                res.Success = true;
                res.UpdateAvailable = avail;
                res.DisplayVersion = cleanLatest;
                res.FolderName = cleanLatest;
                res.TagOrRef = tagName;
                res.ReleaseUrl = releaseUrl;
                return res;
            }
        }
        catch (Exception ex)
        {
            res.ErrorMessage = SanitizeLogText(ex.Message);
            CPH.LogWarn($"{LogTag} Update check failed ({channel}): {res.ErrorMessage}");
            return res;
        }
    }

    private UpdateDownloadResult PerformUpdateDownload(bool forceDownload, bool fullImport, string overrideChannel = null, bool allowDowngrade = false)
    {
        UpdateCheckResult check = PerformUpdateCheck(overrideChannel);
        var dl = new UpdateDownloadResult
        {
            Success = false,
            Channel = check.Channel,
            DisplayVersion = check.DisplayVersion ?? ScriptVersion,
            ReleaseUrl = check.ReleaseUrl ?? GitHubReleasesFallbackUrl
        };

        if (!check.Success) { dl.ErrorMessage = check.ErrorMessage; return dl; }
        if (!check.UpdateAvailable && !forceDownload && !allowDowngrade) { dl.UpToDate = true; return dl; }
        if (string.IsNullOrEmpty(check.FolderName) || !StrictFolderRegex.IsMatch(check.FolderName))
        {
            dl.ErrorMessage = "Ungültiger Zielordnername.";
            return dl;
        }

        try
        {
            string kind = fullImport ? "import" : "update";
            string rawUrl = string.Format(CultureInfo.InvariantCulture, GitHubRawFileUrlTemplate, Uri.EscapeDataString(check.TagOrRef), kind + ".sb");
            string content = DownloadImportString(rawUrl, UpdateDownloadTimeoutMs);
            if (string.IsNullOrEmpty(content) && !fullImport)
            {
                kind = "import";
                rawUrl = string.Format(CultureInfo.InvariantCulture, GitHubRawFileUrlTemplate, Uri.EscapeDataString(check.TagOrRef), "import.sb");
                content = DownloadImportString(rawUrl, UpdateDownloadTimeoutMs);
            }
            if (string.IsNullOrEmpty(content))
            {
                dl.ErrorMessage = "Download fehlgeschlagen (" + kind + ".sb).";
                return dl;
            }

            content = content.Trim();
            if (!ValidateStreamerBotImportPayload(content, out string valErr))
            {
                dl.ErrorMessage = "Integritätsprüfung fehlgeschlagen: " + valErr;
                return dl;
            }

            if (RequireSha256Verification)
            {
                string shaFileName = kind == "update" ? "update.sb" : "import.sb";
                string sumsUrl = string.Format(CultureInfo.InvariantCulture, GitHubRawFileUrlTemplate, Uri.EscapeDataString(check.TagOrRef), Sha256SumsFileName);
                byte[] sumsBytes = HttpGetBoundedBytes(sumsUrl, "raw.githubusercontent.com", "text/plain", UpdateCheckTimeoutMs, MaxSha256SumsBytes);
                string sumsContent = sumsBytes != null ? Encoding.UTF8.GetString(sumsBytes) : null;
                if (!VerifyPayloadSha256(content, shaFileName, sumsContent, out string shaError))
                {
                    dl.ErrorMessage = "SHA-256-Prüfung fehlgeschlagen: " + shaError;
                    return dl;
                }
            }

            EnsurePluginDirectoryAndReadmeLink();
            string baseDir = Path.GetFullPath(GetUpdateOutputDirectory());
            string verDir = Path.GetFullPath(GetUpdateVersionDirectory(check.FolderName));
            string basePrefix = baseDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ? baseDir : baseDir + Path.DirectorySeparatorChar;
            if (!verDir.StartsWith(basePrefix, StringComparison.OrdinalIgnoreCase))
            {
                dl.ErrorMessage = "Pfad außerhalb des Update-Ordners.";
                return dl;
            }

            Directory.CreateDirectory(verDir);
            string filePath = Path.GetFullPath(Path.Combine(verDir, kind + ".sb"));
            File.WriteAllText(filePath, content, Encoding.ASCII);
            bool copied = TryCopyToClipboard(content);

            if (check.Channel == "dev" && !string.IsNullOrEmpty(check.RemoteSha))
            {
                string shortDlSha = check.RemoteSha.Trim().ToLowerInvariant();
                if (shortDlSha.Length > 7) shortDlSha = shortDlSha.Substring(0, 7);
                CPH.SetGlobalVar(VarInstalledDevSha, shortDlSha, true);
            }
            else if (check.Channel == "stable")
            {
                CPH.SetGlobalVar(VarInstalledDevSha, "", true);
            }
            CPH.SetGlobalVar(VarUpdateAvailable, "false", true);
            CPH.SetGlobalVar(VarUpdateChannel, check.Channel, true);

            dl.Success = true;
            dl.CopiedToClipboard = copied;
            dl.FilePath = filePath;
            return dl;
        }
        catch (Exception ex)
        {
            dl.ErrorMessage = SanitizeLogText(ex.Message);
            return dl;
        }
    }

    private void TryRunScheduledUpdateCheck(string lang)
    {
        RewardMenuSettings s = GetLoadedSettings();
        if (s == null || !s.CheckForUpdates) return;
        string raw = GetGlobalStringRaw(VarLastUpdateCheckIso);
        if (!string.IsNullOrEmpty(raw) && DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime lastUtc))
        {
            if ((GetUtcNow() - lastUtc).TotalHours < UpdateCheckIntervalHours) return;
        }
        RunUpdateCheck(lang, isManualCommand: false);
    }

    private void RunUpdateCheck(string lang, bool isManualCommand)
    {
        UpdateCheckResult check = PerformUpdateCheck();
        if (!check.Success)
        {
            if (isManualCommand)
                SafeSendMessage(Msg("rmMsgUpdateCheckFailed", lang).Replace("%currentVersion%", ScriptVersion));
            return;
        }
        if (check.UpdateAvailable)
        {
            RewardMenuSettings s = GetLoadedSettings();
            if (isManualCommand || (s != null && s.UpdateNotifyChat))
            {
                SafeSendMessage(Msg("rmMsgUpdateAvailable", lang)
                    .Replace("%currentVersion%", ScriptVersion)
                    .Replace("%latestVersion%", check.DisplayVersion)
                    .Replace("%url%", check.ReleaseUrl));
            }
        }
        else if (isManualCommand)
        {
            SafeSendMessage(Msg("rmMsgUpdateUpToDate", lang)
                .Replace("%currentVersion%", ScriptVersion)
                .Replace("%latestVersion%", check.DisplayVersion)
                .Replace("%url%", check.ReleaseUrl));
        }
    }

    // =========================================================================
    // PROTECTED VIRTUAL HOOKS & PATHS
    // =========================================================================
    protected virtual DateTime GetUtcNow() { return DateTime.UtcNow; }
    protected virtual string FetchLatestReleaseJson(string apiUrl, int timeoutMs)
    {
        byte[] data = HttpGetBoundedBytes(apiUrl, "api.github.com", "application/vnd.github+json", timeoutMs, MaxReleaseJsonBytes);
        return data == null ? null : Encoding.UTF8.GetString(data);
    }
    protected virtual string DownloadImportString(string rawUrl, int timeoutMs)
    {
        byte[] data = HttpGetBoundedBytes(rawUrl, "raw.githubusercontent.com", "text/plain", timeoutMs, MaxImportDownloadBytes);
        return data == null ? null : Encoding.UTF8.GetString(data);
    }
    protected virtual string GetPluginRootDirectory()
    {
        return Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, PluginsRootFolderName), GitHubRepoName);
    }
    protected virtual string GetUpdateOutputDirectory()
    {
        return Path.Combine(GetPluginRootDirectory(), PluginUpdatesFolderName);
    }
    protected virtual string GetUpdateVersionDirectory(string folderName)
    {
        return Path.Combine(GetUpdateOutputDirectory(), folderName);
    }
    protected virtual string GetDataDirectory()
    {
        return Path.Combine(GetPluginRootDirectory(), PluginDataFolderName);
    }
    private string GetSettingsFilePath() { return Path.Combine(GetDataDirectory(), PluginSettingsFileName); }
    private string GetSettingsBackupDirectory() { return Path.Combine(GetDataDirectory(), PluginBackupsFolderName); }

    private void EnsurePluginDirectoryAndReadmeLink()
    {
        try
        {
            string root = Path.GetFullPath(GetPluginRootDirectory());
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(GetDataDirectory());
            string urlPath = Path.Combine(root, PluginReadmeUrlFallbackFileName);
            string lnkPath = Path.Combine(root, PluginReadmeLinkFileName);
            if (!File.Exists(lnkPath) && !File.Exists(urlPath))
                File.WriteAllText(urlPath, "[InternetShortcut]\r\nURL=" + GitHubRepoUrl + "\r\n", new UTF8Encoding(false));
        }
        catch { }
    }

    // =========================================================================
    // SETTINGS PERSISTENCE & AUTO-BACKUPS
    // =========================================================================
    private RewardMenuSettings GetLoadedSettings()
    {
        lock (SettingsLock)
        {
            string filePath = GetSettingsFilePath();
            try
            {
                if (File.Exists(filePath))
                {
                    DateTime writeUtc = File.GetLastWriteTimeUtc(filePath);
                    if (CachedSettings != null && CachedSettingsWriteUtc == writeUtc)
                        return CachedSettings;

                    string json = File.ReadAllText(filePath, Encoding.UTF8);
                    RewardMenuSettings loaded = JsonConvert.DeserializeObject<RewardMenuSettings>(json) ?? RewardMenuSettings.CreateDefaults();
                    loaded.Normalize();
                    loaded.Language = NormalizeLanguage(loaded.Language);
                    CachedSettings = loaded;
                    CachedSettingsWriteUtc = writeUtc;
                    return loaded;
                }
            }
            catch (Exception ex)
            {
                CPH.LogWarn($"{LogTag} Could not read settings.json: {SanitizeLogText(ex.Message)}");
            }

            RewardMenuSettings defaults = RewardMenuSettings.CreateDefaults();
            defaults.Language = NormalizeLanguage(defaults.Language);
            if (HasLegacySettings())
                CPH.LogInfo($"{LogTag} Legacy settings detected; using defaults.");
            SaveSettingsWithBackupInternal(defaults, false);
            return defaults;
        }
    }

    private bool HasLegacySettings()
    {
        return false;
    }

    private bool SaveSettingsWithBackup(RewardMenuSettings settings, bool createBackup = true)
    {
        lock (SettingsLock)
        {
            return SaveSettingsWithBackupInternal(settings, createBackup);
        }
    }

    private bool SaveSettingsWithBackupInternal(RewardMenuSettings settings, bool createBackup)
    {
        try
        {
            EnsurePluginDirectoryAndReadmeLink();
            RewardMenuSettings normalized = (settings ?? RewardMenuSettings.CreateDefaults()).Clone();
            normalized.Normalize();

            string dataDir = GetDataDirectory();
            Directory.CreateDirectory(dataDir);
            string filePath = GetSettingsFilePath();

            if (createBackup && File.Exists(filePath))
            {
                try
                {
                    string backupDir = GetSettingsBackupDirectory();
                    Directory.CreateDirectory(backupDir);
                    string stamp = GetUtcNow().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                    File.Copy(filePath, Path.Combine(backupDir, "settings-" + stamp + ".json"), true);

                    string[] files = Directory.GetFiles(backupDir, "settings-*.json");
                    Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                    int excess = files.Length - MaxSettingsBackups;
                    for (int i = 0; i < excess; i++)
                    {
                        try { File.Delete(files[i]); } catch { }
                    }
                }
                catch { }
            }

            string json = JsonConvert.SerializeObject(normalized, Formatting.Indented);
            string tmpPath = filePath + ".tmp";
            File.WriteAllText(tmpPath, json, new UTF8Encoding(false));
            if (File.Exists(filePath)) File.Delete(filePath);
            File.Move(tmpPath, filePath);

            CachedSettings = normalized;
            CachedSettingsWriteUtc = File.GetLastWriteTimeUtc(filePath);
            CPH.SetGlobalVar(VarUpdateChannel, normalized.UpdateChannel, true);
            CPH.SetGlobalVar(VarLanguage, normalized.Language, true);
            return true;
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} Could not save settings.json: {SanitizeLogText(ex.Message)}");
            return false;
        }
    }

    // =========================================================================
    // GITHUB HTTP & SECURITY HELPERS (PRIVATE REPO TOKEN SUPPORT!)
    // =========================================================================
    private const string DpapiSecretPrefix = "dpapi:";

    private static bool ResolveProtectedDataTypes(out Type pdType, out Type scopeType)
    {
        pdType = Type.GetType("System.Security.Cryptography.ProtectedData, System.Security, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a", false)
            ?? Type.GetType("System.Security.Cryptography.ProtectedData, System.Security.Cryptography.ProtectedData", false)
            ?? Type.GetType("System.Security.Cryptography.ProtectedData, System.Security", false);
        scopeType = Type.GetType("System.Security.Cryptography.DataProtectionScope, System.Security, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a", false)
            ?? Type.GetType("System.Security.Cryptography.DataProtectionScope, System.Security.Cryptography.ProtectedData", false)
            ?? Type.GetType("System.Security.Cryptography.DataProtectionScope, System.Security", false);
        if (pdType == null || scopeType == null)
        {
            try
            {
                System.Reflection.Assembly asm = System.Reflection.Assembly.Load("System.Security, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a");
                if (asm != null)
                {
                    pdType = asm.GetType("System.Security.Cryptography.ProtectedData", false);
                    scopeType = asm.GetType("System.Security.Cryptography.DataProtectionScope", false);
                }
            }
            catch { }
        }
        return pdType != null && scopeType != null;
    }

    private static bool TryProtectSecretDpapi(string plainText, out string protectedText)
    {
        protectedText = null;
        try
        {
            if (!ResolveProtectedDataTypes(out Type pdType, out Type scopeType))
                return false;

            object currentUserScope = Enum.Parse(scopeType, "CurrentUser");
            var method = pdType.GetMethod("Protect", new Type[] { typeof(byte[]), typeof(byte[]), scopeType });
            if (method == null)
                return false;

            byte[] plainBytes = new UTF8Encoding(false).GetBytes(plainText);
            byte[] cipherBytes = (byte[])method.Invoke(null, new object[] { plainBytes, null, currentUserScope });
            if (cipherBytes == null || cipherBytes.Length == 0)
                return false;

            protectedText = DpapiSecretPrefix + Convert.ToBase64String(cipherBytes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryUnprotectSecretDpapi(string storedText, out string plainText)
    {
        plainText = null;
        try
        {
            if (string.IsNullOrEmpty(storedText) || !storedText.StartsWith(DpapiSecretPrefix, StringComparison.Ordinal))
                return false;

            if (!ResolveProtectedDataTypes(out Type pdType, out Type scopeType))
                return false;

            object currentUserScope = Enum.Parse(scopeType, "CurrentUser");
            var method = pdType.GetMethod("Unprotect", new Type[] { typeof(byte[]), typeof(byte[]), scopeType });
            if (method == null)
                return false;

            byte[] cipherBytes = Convert.FromBase64String(storedText.Substring(DpapiSecretPrefix.Length).Trim());
            byte[] plainBytes = (byte[])method.Invoke(null, new object[] { cipherBytes, null, currentUserScope });
            if (plainBytes == null)
                return false;

            plainText = new UTF8Encoding(false).GetString(plainBytes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string StripSecretControlChars(string input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        var sb = new StringBuilder(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            if (!char.IsControl(input[i])) sb.Append(input[i]);
        }
        return sb.ToString();
    }

    protected string ReadSecretFile(string fileName)
    {
        try
        {
            string safeName = Path.GetFileName(fileName ?? "");
            if (string.IsNullOrEmpty(safeName)) return "";
            string path = Path.Combine(GetDataDirectory(), safeName);
            if (!File.Exists(path)) return "";
            string raw = StripSecretControlChars(File.ReadAllText(path, Encoding.UTF8)).Trim();
            if (raw.StartsWith(DpapiSecretPrefix, StringComparison.Ordinal))
            {
                return TryUnprotectSecretDpapi(raw, out string decrypted)
                    ? StripSecretControlChars(decrypted).Trim()
                    : "";
            }
            if (!string.IsNullOrEmpty(raw))
            {
                try { SaveSecretFile(safeName, raw); } catch { }
            }
            return raw;
        }
        catch
        {
            return "";
        }
    }

    protected bool SaveSecretFile(string fileName, string secretValue)
    {
        try
        {
            string safeName = Path.GetFileName(fileName ?? "");
            if (string.IsNullOrEmpty(safeName)) return false;
            string dataDir = GetDataDirectory();
            Directory.CreateDirectory(dataDir);
            string path = Path.Combine(dataDir, safeName);
            string cleaned = SanitizeLogText(secretValue ?? "").Trim();
            if (string.IsNullOrEmpty(cleaned))
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }
            if (!TryProtectSecretDpapi(cleaned, out string toWrite) || string.IsNullOrEmpty(toWrite) || !toWrite.StartsWith(DpapiSecretPrefix, StringComparison.Ordinal))
            {
                CPH.LogWarn($"{LogTag} DPAPI nicht verfügbar - Secret wurde NICHT gespeichert (kein Klartext-Fallback).");
                return false;
            }
            string tmpPath = path + ".tmp";
            File.WriteAllText(tmpPath, toWrite, new UTF8Encoding(false));
            if (File.Exists(path))
                File.Replace(tmpPath, path, null);
            else
                File.Move(tmpPath, path);
            return true;
        }
        catch (Exception ex)
        {
            CPH.LogWarn($"{LogTag} Failed to save secret file: {SanitizeLogText(ex.Message)}");
            return false;
        }
    }

    private string GetOptionalGitHubToken()
    {
        try
        {
            string fileTok = ReadSecretFile(GitHubTokenFileName);
            if (!string.IsNullOrWhiteSpace(fileTok)) return fileTok;
            string envTok = Environment.GetEnvironmentVariable(GitHubTokenEnvVar);
            if (!string.IsNullOrWhiteSpace(envTok)) return SanitizeLogText(envTok).Trim();
            string pcTokenPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, PluginsRootFolderName, "sbot_plugin_center", PluginDataFolderName, GitHubTokenFileName);
            if (File.Exists(pcTokenPath))
            {
                string raw = StripSecretControlChars(File.ReadAllText(pcTokenPath, Encoding.UTF8)).Trim();
                if (raw.StartsWith(DpapiSecretPrefix, StringComparison.Ordinal))
                {
                    if (TryUnprotectSecretDpapi(raw, out string dec) && !string.IsNullOrWhiteSpace(dec))
                        return StripSecretControlChars(dec).Trim();
                }
                else if (!string.IsNullOrWhiteSpace(raw))
                {
                    return raw;
                }
            }
        }
        catch { }
        return "";
    }

    private byte[] HttpGetBoundedBytes(string url, string expectedHost, string acceptHeader, int timeoutMs, int maxBytes)
    {
        try
        {
            string currentUrl = url;
            bool stripAuth = false;
            for (int hop = 0; hop <= 3; hop++)
            {
                if (!Uri.TryCreate(currentUrl, UriKind.Absolute, out Uri parsedUri) ||
                    !string.Equals(parsedUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                    return null;
                bool hostOk = string.Equals(parsedUri.Host, expectedHost, StringComparison.OrdinalIgnoreCase) ||
                              parsedUri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
                if (!hostOk) return null;

                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create(parsedUri);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.AllowAutoRedirect = false;
                req.UserAgent = GitHubRepoName + "/" + ScriptVersion;
                req.Accept = acceptHeader;
                req.Headers["X-GitHub-Api-Version"] = "2022-11-28";

                string token = stripAuth ? "" : GetOptionalGitHubToken();
                if (!string.IsNullOrEmpty(token))
                    req.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;

                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    int code = (int)resp.StatusCode;
                    if (code >= 300 && code < 400)
                    {
                        string loc = resp.Headers["Location"];
                        if (string.IsNullOrWhiteSpace(loc)) return null;
                        currentUrl = new Uri(parsedUri, loc).AbsoluteUri;
                        stripAuth = true;
                        continue;
                    }
                    using (var stream = resp.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        if (stream == null) return null;
                        byte[] buf = new byte[8192];
                        int read;
                        int total = 0;
                        while ((read = stream.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += read;
                            if (total > maxBytes) throw new InvalidOperationException("HTTP response exceeded max bytes.");
                            ms.Write(buf, 0, read);
                        }
                        return ms.ToArray();
                    }
                }
            }
            return null;
        }
        catch (WebException wex)
        {
            var httpResp = wex.Response as HttpWebResponse;
            if (httpResp != null)
            {
                int code = (int)httpResp.StatusCode;
                if (code == 401 || code == 403 || code == 404)
                    CPH.LogWarn($"{LogTag} GitHub HTTP {code}: Für das private Repo '{GitHubRepoOwner}/{GitHubRepoName}' bitte ein Fine-Grained PAT (Contents: Read-only) in plugins\\{GitHubRepoName}\\data\\github_token.txt ablegen.");
            }
            return null;
        }
        catch (Exception ex)
        {
            CPH.LogWarn($"{LogTag} HTTP GET failed: {SanitizeLogText(ex.Message)}");
            return null;
        }
    }

    private bool VerifyPayloadSha256(string payloadText, string expectedFileName, string sha256SumsContent, out string error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(sha256SumsContent))
        {
            error = "SHA256SUMS fehlt oder konnte nicht geladen werden.";
            return false;
        }

        string expectedHash = null;
        string[] lines = sha256SumsContent.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                continue;

            int sep = line.IndexOfAny(new char[] { ' ', '\t' });
            if (sep <= 0)
                continue;

            string hashPart = line.Substring(0, sep).Trim().ToLowerInvariant();
            string namePart = line.Substring(sep).Trim().TrimStart('*');
            if (string.Equals(Path.GetFileName(namePart), expectedFileName, StringComparison.OrdinalIgnoreCase) &&
                hashPart.Length == 64)
            {
                expectedHash = hashPart;
                break;
            }
        }

        if (string.IsNullOrEmpty(expectedHash))
        {
            error = "Kein SHA-256-Eintrag für '" + expectedFileName + "' in SHA256SUMS gefunden.";
            return false;
        }

        using (var sha = SHA256.Create())
        {
            Func<string, string> computeHex = delegate (string txt)
            {
                byte[] h = sha.ComputeHash(new UTF8Encoding(false).GetBytes(txt ?? ""));
                var hex = new StringBuilder(64);
                for (int i = 0; i < h.Length; i++)
                    hex.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return hex.ToString();
            };
            string rawPayload = payloadText ?? "";
            string actualHash = computeHex(rawPayload);
            bool matched = string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase);
            if (!matched && !rawPayload.EndsWith("\n", StringComparison.Ordinal))
                matched = string.Equals(computeHex(rawPayload + "\n"), expectedHash, StringComparison.OrdinalIgnoreCase);
            if (!matched)
            {
                string trimmedPayload = rawPayload.Trim();
                if (trimmedPayload.Length != rawPayload.Length)
                    matched = string.Equals(computeHex(trimmedPayload), expectedHash, StringComparison.OrdinalIgnoreCase);
            }

            if (!matched)
            {
                error = "Hash-Abweichung für '" + expectedFileName + "' (erwartet: " + expectedHash.Substring(0, 12) + "..., erhalten: " + actualHash.Substring(0, 12) + "...).";
                return false;
            }
        }
        return true;
    }

    private bool ValidateStreamerBotImportPayload(string payload, out string error)
    {
        error = "";
        try
        {
            byte[] raw = Convert.FromBase64String(payload);
            if (raw.Length < 10 || raw[0] != (byte)'S' || raw[1] != (byte)'B' || raw[2] != (byte)'A' || raw[3] != (byte)'E')
            {
                error = "Ungültiger SBAE-Header.";
                return false;
            }
            using (var input = new MemoryStream(raw, 4, raw.Length - 4))
            using (var gz = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                int read;
                int total = 0;
                while ((read = gz.Read(buf, 0, buf.Length)) > 0)
                {
                    total += read;
                    if (total > MaxImportDecompressedBytes) { error = "Paket überschreitet Größenlimit."; return false; }
                    output.Write(buf, 0, read);
                }
                JObject obj = JObject.Parse(Encoding.UTF8.GetString(output.ToArray()));
                if (obj["data"] == null || obj["data"]["actions"] == null)
                {
                    error = "Keine Streamer.bot-Actions im Paket.";
                    return false;
                }
                return true;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private bool TryCopyToClipboard(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        try
        {
            var psi = new ProcessStartInfo("clip.exe")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                CreateNoWindow = true
            };
            using (var proc = Process.Start(psi))
            {
                if (proc == null) return false;
                proc.StandardInput.Write(text);
                proc.StandardInput.Close();
                proc.WaitForExit(3000);
                return proc.ExitCode == 0;
            }
        }
        catch { return false; }
    }

    // =========================================================================
    // CHANGELOG LOADER (TAB 6)
    // =========================================================================
    private class ChangelogEntry
    {
        public string Badge { get; set; }
        public string RefCode { get; set; }
        public string DateText { get; set; }
        public string Title { get; set; }
        public string Details { get; set; }
        public string Url { get; set; }
    }

    private List<ChangelogEntry> FetchRepositoryChangelog(string mode, out string errorMsg)
    {
        errorMsg = "";
        var items = new List<ChangelogEntry>();
        bool isDev = string.Equals(mode, "dev", StringComparison.OrdinalIgnoreCase);
        string apiUrl = isDev ? GitHubDevCommitsListUrl : GitHubReleasesListUrl;

        try
        {
            byte[] rawBytes = HttpGetBoundedBytes(apiUrl, "api.github.com", "application/vnd.github+json", UpdateCheckTimeoutMs, MaxChangelogJsonBytes);
            if (rawBytes == null || rawBytes.Length == 0)
            {
                errorMsg = "Keine Antwort von GitHub (bei privatem Repo: data\\github_token.txt prüfen).";
                return items;
            }

            JArray arr = JArray.Parse(Encoding.UTF8.GetString(rawBytes));
            for (int i = 0; i < arr.Count; i++)
            {
                JObject obj = arr[i] as JObject;
                if (obj == null) continue;

                if (isDev)
                {
                    string sha = (obj["sha"] != null ? obj["sha"].ToString() : "").Trim();
                    string shortSha = sha.Length >= 7 ? sha.Substring(0, 7) : sha;
                    string htmlUrl = (obj["html_url"] != null ? obj["html_url"].ToString() : "").Trim();
                    if (string.IsNullOrEmpty(htmlUrl)) htmlUrl = GitHubDevCommitsWebUrl;

                    JObject commitObj = obj["commit"] as JObject;
                    string rawMsg = commitObj != null && commitObj["message"] != null ? commitObj["message"].ToString() : "";
                    string dateRaw = "";
                    if (commitObj != null)
                    {
                        JObject authorObj = commitObj["author"] as JObject;
                        if (authorObj != null && authorObj["date"] != null)
                            dateRaw = authorObj["date"].ToString();
                    }

                    string[] lines = rawMsg.Replace("\r\n", "\n").Split('\n');
                    string title = lines.Length > 0 ? lines[0].Trim() : "(ohne Nachricht)";
                    var detailSb = new StringBuilder();
                    for (int l = 1; l < lines.Length; l++)
                    {
                        string ln = lines[l].Trim();
                        if (ln.Length == 0) continue;
                        if (detailSb.Length > 0) detailSb.Append("\n");
                        detailSb.Append(ln);
                        if (detailSb.Length >= 280) break;
                    }

                    string badge = "COMMIT";
                    string lower = title.ToLowerInvariant();
                    if (lower.StartsWith("fix")) badge = "FIX";
                    else if (lower.StartsWith("feat")) badge = "FEAT";
                    else if (lower.StartsWith("refactor") || lower.StartsWith("perf")) badge = "IMPROVE";
                    else if (lower.StartsWith("docs")) badge = "DOCS";
                    else if (lower.StartsWith("chore")) badge = "CHORE";

                    items.Add(new ChangelogEntry { Badge = badge, RefCode = shortSha, DateText = FormatIsoLocalShort(dateRaw), Title = title, Details = detailSb.ToString(), Url = htmlUrl });
                }
                else
                {
                    bool isDraft = obj["draft"] != null && obj["draft"].Value<bool>();
                    if (isDraft) continue;
                    string tag = (obj["tag_name"] != null ? obj["tag_name"].ToString() : "").Trim();
                    string name = (obj["name"] != null ? obj["name"].ToString() : "").Trim();
                    if (string.IsNullOrEmpty(name)) name = tag;
                    string published = obj["published_at"] != null ? obj["published_at"].ToString() : "";
                    string body = (obj["body"] != null ? obj["body"].ToString() : "").Replace("\r\n", "\n").Trim();
                    if (body.Length > 420) body = body.Substring(0, 417).TrimEnd() + "...";
                    string htmlUrl = (obj["html_url"] != null ? obj["html_url"].ToString() : "").Trim();
                    if (string.IsNullOrEmpty(htmlUrl)) htmlUrl = GitHubReleasesWebUrl;

                    items.Add(new ChangelogEntry { Badge = "RELEASE", RefCode = tag, DateText = FormatIsoLocalShort(published), Title = name, Details = body, Url = htmlUrl });
                }
            }
        }
        catch (Exception ex)
        {
            errorMsg = SanitizeLogText(ex.Message);
        }
        return items;
    }

    // =========================================================================
    // PERMISSION, VERSION & STRING HELPERS
    // =========================================================================
    private bool HasBroadcasterPermission(out string userName)
    {
        userName = GetArgString("user");
        if (string.IsNullOrEmpty(userName)) userName = GetArgString("userName");
        if (string.IsNullOrEmpty(userName)) userName = "User";

        if (ParseBoolString(GetArgString("isFromSharedChatGuest"), false))
            return false;
        if (ParseBoolString(GetArgString("isBroadcaster"), false) || ParseBoolString(GetArgString("broadcastUser"), false))
            return true;
        if (string.Equals(GetArgString("role"), "4", StringComparison.Ordinal))
            return true;
        string uid = GetArgString("userId");
        string buid = GetArgString("broadcastUserId");
        if (!string.IsNullOrEmpty(uid) && !string.IsNullOrEmpty(buid) && string.Equals(uid, buid, StringComparison.Ordinal))
            return true;
        try
        {
            var bc = CPH.TwitchGetBroadcaster();
            if (bc != null)
            {
                if (!string.IsNullOrEmpty(uid) && string.Equals(uid, bc.UserId, StringComparison.Ordinal)) return true;
                if (!string.IsNullOrEmpty(userName) && string.Equals(userName, bc.UserLogin, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch { }
        return false;
    }

    private bool IsManualUpdateRateLimited()
    {
        string raw = GetGlobalStringRaw(VarLastManualUpdateIso);
        if (string.IsNullOrEmpty(raw)) return false;
        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime dt))
            return (GetUtcNow() - dt).TotalSeconds < ManualUpdateCooldownSeconds;
        return false;
    }

    private string ValidateReleaseUrl(string rawUrl)
    {
        if (!string.IsNullOrWhiteSpace(rawUrl) && rawUrl.StartsWith(GitHubReleaseUrlPrefix, StringComparison.OrdinalIgnoreCase))
            return rawUrl;
        return GitHubReleasesFallbackUrl;
    }

    private string NormalizeVersionString(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
        int dash = s.IndexOf('-');
        if (dash > 0) s = s.Substring(0, dash);
        return s.Trim();
    }

    private bool IsNewerVersion(string currentVer, string remoteVer)
    {
        string c = NormalizeVersionString(currentVer);
        string r = NormalizeVersionString(remoteVer);
        if (Version.TryParse(c, out Version vc) && Version.TryParse(r, out Version vr))
            return vr > vc;
        return false;
    }

    private string FormatIsoLocalShort(string isoUtc)
    {
        if (string.IsNullOrEmpty(isoUtc)) return "";
        if (DateTime.TryParse(isoUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsed))
            return parsed.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
        return isoUtc;
    }

    private string FormatChatSafePath(string fullPath, bool isDirectory)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) return "";
        try
        {
            string baseDir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
            string full = Path.GetFullPath(fullPath);
            if (full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
            {
                string rel = full.Substring(baseDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return isDirectory ? rel : rel;
            }
            return isDirectory ? Path.GetFileName(full) : Path.GetFileName(full);
        }
        catch { return ""; }
    }

    private string GetArgString(string key)
    {
        if (args == null) return "";
        foreach (string k in args.Keys)
        {
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                return args[k] != null ? args[k].ToString().Trim() : "";
        }
        return "";
    }

    private string GetGlobalStringRaw(string key)
    {
        try
        {
            string v = CPH.GetGlobalVar<string>(key, true);
            return v != null ? v.Trim() : "";
        }
        catch { return ""; }
    }

    private bool ParseBoolString(string raw, bool fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string s = raw.Trim().ToLowerInvariant();
        if (s == "true" || s == "1" || s == "yes" || s == "on" || s == "ja") return true;
        if (s == "false" || s == "0" || s == "no" || s == "off" || s == "nein") return false;
        return fallback;
    }

    private string SanitizeLogText(string input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        string cleaned = input.Replace("\r", " ").Replace("\n", " ");
        return cleaned.Length > 300 ? cleaned.Substring(0, 300) + "..." : cleaned;
    }

    private string SanitizeUserName(string user)
    {
        if (string.IsNullOrEmpty(user)) return "User";
        string c = user.Replace("\r", "").Replace("\n", "").Trim();
        return c.Length > 64 ? c.Substring(0, 64) : c;
    }

    private void SafeSendMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        string s = message.Replace("\r", " ").Replace("\n", " ").Trim();
        if (s.Length > MaxChatMessageLength) s = s.Substring(0, MaxChatMessageLength);
        try { CPH.SendMessage(s, true); } catch { }
    }

    // =========================================================================
    // MULTILINGUAL i18n SYSTEM (8 BUILT-IN LANGUAGES + CUSTOM + OS AUTO-DETECT)
    // =========================================================================
    protected virtual string GetOsCultureName()
    {
        try
        {
            var ui = CultureInfo.CurrentUICulture;
            if (ui != null && !string.IsNullOrEmpty(ui.Name)) return ui.Name;
            var inst = CultureInfo.InstalledUICulture;
            if (inst != null && !string.IsNullOrEmpty(inst.Name)) return inst.Name;
        }
        catch { }
        return "en";
    }

    protected string DetectSystemLanguage()
    {
        string raw = (GetOsCultureName() ?? "").Trim().ToLowerInvariant().Replace("_", "-");
        if (string.IsNullOrEmpty(raw)) return "en";
        if (raw == "de" || raw.StartsWith("de-")) return "de";
        if (raw == "en" || raw.StartsWith("en-")) return "en";
        if (raw == "es" || raw.StartsWith("es-")) return "es";
        if (raw == "fr" || raw.StartsWith("fr-")) return "fr";
        if (raw == "pt" || raw.StartsWith("pt-")) return "pt-br";
        if (raw == "tr" || raw.StartsWith("tr-")) return "tr";
        if (raw == "nl" || raw.StartsWith("nl-")) return "nl";
        if (raw == "pl" || raw.StartsWith("pl-")) return "pl";
        return "en";
    }

    protected string ResolveGuiLanguage(string lang)
    {
        string normalized = NormalizeLanguage(lang);
        return normalized == "custom" ? "en" : normalized;
    }

    private static int GetGuiLangIndex(string lang)
    {
        if (string.IsNullOrEmpty(lang)) return 1;
        switch (lang.Trim().ToLowerInvariant())
        {
            case "de": return 0;
            case "en": return 1;
            case "es": return 2;
            case "fr": return 3;
            case "pt-br": return 4;
            case "tr": return 5;
            case "nl": return 6;
            case "pl": return 7;
            default: return 1;
        }
    }

    // [0]=de, [1]=en, [2]=es, [3]=fr, [4]=pt-br, [5]=tr, [6]=nl, [7]=pl
    private static readonly Dictionary<string, string[]> GuiTexts = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["hdr_title"] = new[] { "🎛️ Reward Menu Controller", "🎛️ Reward Menu Controller", "🎛️ Controlador de Menú de Recompensas", "🎛️ Contrôleur de Menu Récompenses", "🎛️ Controlador de Menu de Recompensas", "🎛️ Ödül Menü Kontrolcüsü", "🎛️ Reward Menu Controller", "🎛️ Kontroler Menu Nagród" },
        ["hdr_chan_dev"] = new[] { "CHANNEL: DEV", "CHANNEL: DEV", "CANAL: DEV", "CANAL : DEV", "CANAL: DEV", "KANAL: DEV", "KANAAL: DEV", "KANAŁ: DEV" },
        ["hdr_chan_stable"] = new[] { "CHANNEL: STABLE", "CHANNEL: STABLE", "CANAL: STABLE", "CANAL : STABLE", "CANAL: STABLE", "KANAL: STABLE", "KANAAL: STABLE", "KANAŁ: STABLE" },
        ["nav_0"] = new[] { "1. Menüs & Struktur", "1. Menus & Structure", "1. Menús y Estructura", "1. Menus & Structure", "1. Menus e Estrutura", "1. Menüler ve Yapı", "1. Menu's & Structuur", "1. Menu i Struktura" },
        ["nav_1"] = new[] { "2. Menü-Simulator", "2. Menu Simulator", "2. Simulador de Menú", "2. Simulateur de Menu", "2. Simulador de Menu", "2. Menü Simülatörü", "2. Menu-simulator", "2. Symulator Menu" },
        ["nav_2"] = new[] { "3. Sprache & Texte", "3. Language & Texts", "3. Idioma y Textos", "3. Langue & Textes", "3. Idioma e Textos", "3. Dil ve Metinler", "3. Taal & Teksten", "3. Język i Teksty" },
        ["nav_3"] = new[] { "4. Update & Kanal", "4. Update & Channel", "4. Actualización y Canal", "4. Mise à jour & Canal", "4. Atualização e Canal", "4. Güncelleme ve Kanal", "4. Update & Kanaal", "4. Aktualizacja i Kanał" },
        ["nav_4"] = new[] { "5. System & Status", "5. System & Status", "5. Sistema y Estado", "5. Système & Statut", "5. Sistema e Status", "5. Sistem ve Durum", "5. Systeem & Status", "5. System i Status" },
        ["nav_5"] = new[] { "6. Changelog", "6. Changelog", "6. Historial", "6. Changelog", "6. Changelog", "6. Değişiklikler", "6. Changelog", "6. Zmiany" },
        ["btn_defaults"] = new[] { "↺ Standardwerte", "↺ Defaults", "↺ Predeterminados", "↺ Par défaut", "↺ Padrões", "↺ Varsayılanlar", "↺ Standaard", "↺ Domyślne" },
        ["btn_close"] = new[] { "Schließen", "Close", "Cerrar", "Fermer", "Fechar", "Kapat", "Sluiten", "Zamknij" },
        ["btn_save"] = new[] { "💾 Speichern", "💾 Save", "💾 Guardar", "💾 Enregistrer", "💾 Salvar", "💾 Kaydet", "💾 Opslaan", "💾 Zapisz" },
        ["status_ready"] = new[] { "Bereit  •  {0}", "Ready  •  {0}", "Listo  •  {0}", "Prêt  •  {0}", "Pronto  •  {0}", "Hazır  •  {0}", "Gereed  •  {0}", "Gotowe  •  {0}" },
        ["status_saved"] = new[] { "Gespeichert (+ Backup)  •  {0}", "Saved (+ backup)  •  {0}", "Guardado (+ copia)  •  {0}", "Enregistré (+ sauvegarde)  •  {0}", "Salvo (+ backup)  •  {0}", "Kaydedildi (+ yedek)  •  {0}", "Opgeslagen (+ back-up)  •  {0}", "Zapisano (+ kopia)  •  {0}" },
        ["msg_defaults_title"] = new[] { "Standardwerte", "Defaults", "Valores predeterminados", "Valeurs par défaut", "Padrões", "Varsayılanlar", "Standaardwaarden", "Wartości domyślne" },
        ["msg_defaults_confirm"] = new[] { "Alle Einstellungen auf Standardwerte zurücksetzen?", "Reset all settings to default values?", "¿Restablecer todos los ajustes a los predeterminados?", "Réinitialiser tous les paramètres par défaut ?", "Redefinir todas as configurações para os padrões?", "Tüm ayarlar varsayılan değerlere sıfırlansın mı?", "Alle instellingen terugzetten naar standaardwaarden?", "Zresetować wszystkie ustawienia do wartości domyślnych?" },
        ["msg_save_err_title"] = new[] { "Speicherfehler", "Save Error", "Error al guardar", "Erreur d'enregistrement", "Erro ao salvar", "Kaydetme Hatası", "Opslagfout", "Błąd zapisu" },
        ["msg_save_err"] = new[] { "Fehler beim Speichern von settings.json.", "Failed to save settings.json.", "Error al guardar settings.json.", "Échec de l'enregistrement de settings.json.", "Falha ao salvar settings.json.", "settings.json kaydedilemedi.", "Fout bij opslaan van settings.json.", "Błąd zapisu settings.json." },

        // Tab 1 & Sub-tabs
        ["subtab_general"] = new[] { "⚙️ Allgemein", "⚙️ General", "⚙️ General", "⚙️ Général", "⚙️ Geral", "⚙️ Genel", "⚙️ Algemeen", "⚙️ Ogólne" },
        ["subtab_vars"] = new[] { "🔧 Erweitert (Variablen)", "🔧 Advanced (Variables)", "🔧 Avanzado (Variables)", "🔧 Avancé (Variables)", "🔧 Avançado (Variáveis)", "🔧 Gelişmiş (Değişkenler)", "🔧 Geavanceerd (Variabelen)", "🔧 Zaawansowane (Zmienne)" },
        ["t1_main_title"] = new[] { "🏠 HAUPTMENÜ & OPTIONEN", "🏠 MAIN MENU & OPTIONS", "🏠 MENÚ PRINCIPAL Y OPCIONES", "🏠 MENU PRINCIPAL & OPTIONS", "🏠 MENU PRINCIPAL E OPÇÕES", "🏠 ANA MENÜ VE SEÇENEKLER", "🏠 HOOFDMENU & OPTIES", "🏠 MENU GŁÓWNE I OPCJE" },
        ["t1_btn_load_rewards"] = new[] { "🔄 Rewards laden", "🔄 Load Rewards", "🔄 Cargar recompensas", "🔄 Charger récompenses", "🔄 Carregar recompensas", "🔄 Ödülleri Yükle", "🔄 Rewards laden", "🔄 Załaduj nagrody" },
        ["t1_chk_enabled"] = new[] { "Reward-Menü-Controller aktivieren", "Enable Reward Menu Controller", "Activar controlador de menú de recompensas", "Activer le contrôleur de menu", "Ativar controlador de menu de recompensas", "Ödül Menü Kontrolcüsünü etkinleştir", "Reward Menu Controller inschakelen", "Włącz kontroler menu nagród" },
        ["t1_main_groups_lbl"] = new[] { "Hauptmenü-Gruppen (kommagetrennt)", "Main menu groups (comma-separated)", "Grupos del menú principal (separados por coma)", "Groupes du menu principal (séparés par virgule)", "Grupos do menu principal (separados por vírgula)", "Ana menü grupları (virgülle ayrılmış)", "Hoofdmenu-groepen (kommagescheiden)", "Grupy menu głównego (oddzielone przecinkami)" },
        ["t1_btn_add_group"] = new[] { "+ Gruppe", "+ Group", "+ Grupo", "+ Groupe", "+ Grupo", "+ Grup", "+ Groep", "+ Grupa" },
        ["t1_main_titles_lbl"] = new[] { "Zusätzliche Haupt-Titel (optional)", "Additional main titles (optional)", "Títulos principales adicionales (opcional)", "Titres principaux supplémentaires (optionnel)", "Títulos principais adicionais (opcional)", "Ek ana başlıklar (isteğe bağlı)", "Extra hoofdtitels (optioneel)", "Dodatkowe tytuły główne (opcjonalne)" },
        ["t1_back_title_lbl"] = new[] { "Zurück-Button Reward-Titel", "Back button reward title", "Título de recompensa del botón Atrás", "Titre de récompense du bouton Retour", "Título da recompensa do botão Voltar", "Geri düğmesi ödül başlığı", "Terug-knop reward-titel", "Tytuł nagrody przycisku Wstecz" },
        ["t1_btn_apply_item"] = new[] { "Übernehmen", "Apply", "Aplicar", "Appliquer", "Aplicar", "Uygula", "Toepassen", "Zastosuj" },
        ["t1_chk_owned"] = new[] { "Nur Streamer.bot-Rewards (IsOurs) schalten", "Only toggle Streamer.bot-owned rewards (IsOurs)", "Solo cambiar recompensas de Streamer.bot (IsOurs)", "Basculer uniquement les récompenses Streamer.bot (IsOurs)", "Alternar apenas recompensas do Streamer.bot (IsOurs)", "Yalnızca Streamer.bot ödüllerini (IsOurs) değiştir", "Alleen Streamer.bot-rewards (IsOurs) schakelen", "Przełączaj tylko nagrody Streamer.bot (IsOurs)" },
        ["t1_chk_known"] = new[] { "Unbekannte/fremde Rewards unberührt lassen", "Leave unknown/external rewards untouched", "Dejar sin cambios recompensas desconocidas", "Laisser les récompenses inconnues intactes", "Deixar recompensas desconhecidas intocadas", "Bilinmeyen/harici ödüllere dokunma", "Onbekende/externe rewards ongemoeid laten", "Pozostaw nieznane nagrody bez zmian" },
        ["t1_chk_notify"] = new[] { "Menüwechsel im Twitch-Chat melden", "Announce menu switches in Twitch chat", "Anunciar cambios de menú en el chat de Twitch", "Annoncer les changements de menu dans le chat", "Anunciar trocas de menu no chat da Twitch", "Menü değişikliklerini Twitch sohbetinde bildir", "Menuwisselingen melden in Twitch-chat", "Ogłaszaj zmiany menu na czacie Twitch" },
        ["t1_chk_refund"] = new[] { "Navigations-Rewards (Menü/Zurück) erstatten", "Auto-refund navigation rewards (Menu/Back)", "Reembolsar recompensas de navegación (Menú/Atrás)", "Rembourser les récompenses de navigation", "Reembolsar recompensas de navegação (Menu/Voltar)", "Gezinme ödüllerini (Menü/Geri) otomatik iade et", "Navigatie-rewards (Menu/Terug) terugbetalen", "Automatycznie zwracaj nagrody nawigacji" },
        ["t1_delay_lbl"] = new[] { "Aktivierungs-Pause (ms)", "Enable delay (ms)", "Retraso de activación (ms)", "Délai d'activation (ms)", "Atraso de ativação (ms)", "Etkinleştirme gecikmesi (ms)", "Activatievertraging (ms)", "Opóźnienie aktywacji (ms)" },
        ["t1_delay_hint"] = new[] { "Reihenfolge-Abstand beim Einschalten (0–2000)", "Order spacing when enabling (0–2000)", "Espaciado de orden al activar (0–2000)", "Espacement d'ordre à l'activation (0–2000)", "Espaçamento de ordem ao ativar (0–2000)", "Etkinleştirirken sıralama aralığı (0–2000)", "Volgorde-interval bij inschakelen (0–2000)", "Odstęp kolejności przy włączaniu (0–2000)" },
        ["t1_submenus_title"] = new[] { "📂 SUBMENÜS", "📂 SUBMENUS", "📂 SUBMENÚS", "📂 SOUS-MENUS", "📂 SUBMENUS", "📂 ALT MENÜLER", "📂 SUBMENU'S", "📂 PODMENU" },
        ["t1_btn_new_sub"] = new[] { "+ Neu", "+ New", "+ Nuevo", "+ Nouveau", "+ Novo", "+ Yeni", "+ Nieuw", "+ Nowe" },
        ["t1_sub_edit_title"] = new[] { "✏️ SUBMENÜ BEARBEITEN", "✏️ EDIT SUBMENU", "✏️ EDITAR SUBMENÚ", "✏️ MODIFIER LE SOUS-MENU", "✏️ EDITAR SUBMENU", "✏️ ALT MENÜYÜ DÜZENLE", "✏️ SUBMENU BEWERKEN", "✏️ EDYTUJ PODMENU" },
        ["t1_sub_id_lbl"] = new[] { "Menü-ID (eindeutig)", "Menu ID (unique)", "ID de menú (único)", "ID du menu (unique)", "ID do menu (único)", "Menü Kimliği (benzersiz)", "Menu-ID (uniek)", "ID menu (unikalne)" },
        ["t1_sub_name_lbl"] = new[] { "Anzeigename", "Display name", "Nombre visible", "Nom affiché", "Nome de exibição", "Görünen ad", "Weergavenaam", "Nazwa wyświetlana" },
        ["t1_sub_entry_lbl"] = new[] { "Eintritts-Reward Titel (welcher Twitch-Reward öffnet dieses Submenü?)", "Entry reward title (which Twitch reward opens this submenu?)", "Título de recompensa de entrada (¿qué recompensa abre este submenú?)", "Titre de récompense d'entrée (quelle récompense ouvre ce sous-menu ?)", "Título da recompensa de entrada (qual recompensa abre este submenu?)", "Giriş ödülü başlığı (bu alt menüyü hangi ödül açar?)", "Toegangsreward-titel (welke Twitch-reward opent dit submenu?)", "Tytuł nagrody wejściowej (która nagroda otwiera to podmenu?)" },
        ["t1_sub_groups_lbl"] = new[] { "Ziel-Gruppen im Submenü (kommagetrennt, z. B. [OCARINA])", "Target groups in submenu (comma-separated, e.g. [OCARINA])", "Grupos destino en submenú (separados por coma, ej. [OCARINA])", "Groupes cibles du sous-menu (ex. [OCARINA])", "Grupos de destino no submenu (ex. [OCARINA])", "Alt menüdeki hedef gruplar (örn. [OCARINA])", "Doelgroepen in submenu (bijv. [OCARINA])", "Grupy docelowe w podmenu (np. [OCARINA])" },
        ["t1_sub_titles_lbl"] = new[] { "Zusätzliche Ziel-Reward-Titel (optional, kommagetrennt)", "Additional target reward titles (optional, comma-separated)", "Títulos de recompensa adicionales (opcional)", "Titres de récompenses supplémentaires (optionnel)", "Títulos de recompensa adicionais (opcional)", "Ek hedef ödül başlıkları (isteğe bağlı)", "Extra doelreward-titels (optioneel)", "Dodatkowe tytuły nagród (opcjonalne)" },
        ["t1_btn_add_reward"] = new[] { "+ Reward", "+ Reward", "+ Recompensa", "+ Récompense", "+ Recompensa", "+ Ödül", "+ Reward", "+ Nagroda" },
        ["t1_sub_parent_lbl"] = new[] { "Übergeordnetes Menü", "Parent menu", "Menú padre", "Menu parent", "Menu pai", "Üst menü", "Bovenliggend menu", "Menu nadrzędne" },
        ["t1_chk_sub_back"] = new[] { "„Zurück“-Button anzeigen", "Show 'Back' button", "Mostrar botón 'Atrás'", "Afficher le bouton 'Retour'", "Mostrar botão 'Voltar'", "'Geri' düğmesini göster", "'Terug'-knop tonen", "Pokaż przycisk 'Wstecz'" },
        ["t1_chk_sub_keepmain"] = new[] { "Hauptmenü zusätzlich sichtbar lassen", "Keep main menu visible as well", "Mantener visible el menú principal", "Garder le menu principal visible", "Manter o menu principal visível", "Ana menüyü de görünür tut", "Hoofdmenu ook zichtbaar houden", "Pozostaw menu główne widoczne" },
        ["t1_btn_apply_sub"] = new[] { "✅ Submenü-Änderungen übernehmen", "✅ Apply Submenu Changes", "✅ Aplicar cambios del submenú", "✅ Appliquer les modifications", "✅ Aplicar alterações do submenu", "✅ Alt Menü Değişikliklerini Uygula", "✅ Submenu-wijzigingen toepassen", "✅ Zastosuj zmiany podmenu" },
        ["t1_dropdown_hint"] = new[] { "💡 Alle Dropdowns werden automatisch mit deinen echten Streamer.bot-Gruppen & Rewards befüllt — kein Copy & Paste nötig!", "💡 All dropdowns are populated automatically with your real Streamer.bot groups & rewards — no copy & paste needed!", "💡 Todos los desplegables se rellenan con tus grupos y recompensas reales de Streamer.bot.", "💡 Toutes les listes sont remplies automatiquement avec vos vrais groupes & récompenses Streamer.bot.", "💡 Todos os menus suspensos são preenchidos com seus grupos e recompensas reais do Streamer.bot.", "💡 Tüm açılır listeler gerçek Streamer.bot gruplarınız ve ödüllerinizle otomatik doldurulur.", "💡 Alle dropdowns worden automatisch gevuld met je echte Streamer.bot-groepen & rewards.", "💡 Wszystkie listy są automatycznie wypełniane prawdziwymi grupami i nagrodami ze Streamer.bot." },

        // Tab 2: Simulator
        ["t2_rb_dry"] = new[] { "🧪 Trockenlauf (sicher)", "🧪 Dry Run (safe)", "🧪 Simulación (segura)", "🧪 Simulation (sûre)", "🧪 Simulação (segura)", "🧪 Kuru Çalıştırma (güvenli)", "🧪 Proefdraaien (veilig)", "🧪 Próba na sucho (bezpieczna)" },
        ["t2_rb_live"] = new[] { "⚡ Live auf Twitch schalten", "⚡ Toggle Live on Twitch", "⚡ Cambiar en vivo en Twitch", "⚡ Basculer en direct sur Twitch", "⚡ Alternar ao vivo na Twitch", "⚡ Twitch'te Canlı Değiştir", "⚡ Live schakelen op Twitch", "⚡ Przełączaj na żywo na Twitch" },
        ["t2_btn_load"] = new[] { "🔄 Echte Rewards aus Streamer.bot laden", "🔄 Load Real Rewards from Streamer.bot", "🔄 Cargar recompensas de Streamer.bot", "🔄 Charger les récompenses Streamer.bot", "🔄 Carregar recompensas do Streamer.bot", "🔄 Streamer.bot'tan Gerçek Ödülleri Yükle", "🔄 Echte rewards uit Streamer.bot laden", "🔄 Załaduj nagrody ze Streamer.bot" },
        ["t2_btn_main"] = new[] { "🏠 Hauptmenü", "🏠 Main Menu", "🏠 Menú principal", "🏠 Menu principal", "🏠 Menu principal", "🏠 Ana Menü", "🏠 Hoofdmenu", "🏠 Menu główne" },
        ["t2_cur_menu_lbl"] = new[] { "📍 Aktuelles Menü:", "📍 Current Menu:", "📍 Menú actual:", "📍 Menu actuel :", "📍 Menu atual:", "📍 Mevcut Menü:", "📍 Huidig menu:", "📍 Bieżące menu:" },
        ["t2_preview_title"] = new[] { "🎮 TWITCH-KANALPUNKTE VORSCHAU (KLICKBAR & SORTIERBAR!)", "🎮 TWITCH CHANNEL POINTS PREVIEW (CLICKABLE & SORTABLE!)", "🎮 VISTA PREVIA DE PUNTOS DE CANAL (¡CLICABLE Y ORDENABLE!)", "🎮 APERÇU POINTS DE CHAÎNE TWITCH (CLIQUABLE & TRIABLE !)", "🎮 PRÉVIA DE PONTOS DO CANAL (CLICÁVEL E ORDENÁVEL!)", "🎮 TWITCH KANAL PUANLARI ÖNİZLEME (TIKLANABİLİR VE SIRALANABİLİR!)", "🎮 TWITCH KANAALPUNTEN VOORBEELD (KLIKBAAR & SORTEERBAAR!)", "🎮 PODGLĄD PUNKTÓW KANAŁU TWITCH (KLIKALNY I SORTOWALNY!)" },
        ["t2_btn_apply_order"] = new[] { "⚡ Reihenfolge auf Twitch", "⚡ Apply Order on Twitch", "⚡ Aplicar orden en Twitch", "⚡ Appliquer l'ordre sur Twitch", "⚡ Aplicar ordem na Twitch", "⚡ Sırayı Twitch'te Uygula", "⚡ Volgorde op Twitch toepassen", "⚡ Zastosuj kolejność na Twitch" },
        ["t2_btn_reset_order"] = new[] { "↺ Sortierung", "↺ Reset Order", "↺ Orden", "↺ Réinitialiser tri", "↺ Redefinir ordem", "↺ Sıralamayı Sıfırla", "↺ Sortering", "↺ Resetuj kolejność" },
        ["t2_prefix_lbl"] = new[] { "🏷️ Sortier-Präfix:", "🏷️ Sort Prefix:", "🏷️ Prefijo de orden:", "🏷️ Préfixe de tri :", "🏷️ Prefixo de ordem:", "🏷️ Sıralama Ön Eki:", "🏷️ Sorteervoorvoegsel:", "🏷️ Prefiks sortowania:" },
        ["t2_btn_rename"] = new[] { "🏷️ Umbenennen (ID bleibt)", "🏷️ Rename (keeps ID)", "🏷️ Renombrar (mantiene ID)", "🏷️ Renommer (garde l'ID)", "🏷️ Renomear (mantém ID)", "🏷️ Yeniden Adlandır (ID korunur)", "🏷️ Hernoemen (behoudt ID)", "🏷️ Zmień nazwy (zachowuje ID)" },
        ["t2_btn_strip"] = new[] { "🧹 Präfixe entfernen", "🧹 Strip Prefixes", "🧹 Quitar prefijos", "🧹 Retirer préfixes", "🧹 Remover prefixos", "🧹 Ön Ekleri Kaldır", "🧹 Voorvoegsels verwijderen", "🧹 Usuń prefiksy" },
        ["t2_log_title"] = new[] { "📋 SIMULATIONS-PROTOKOLL & GRUPPEN", "📋 SIMULATION LOG & GROUPS", "📋 REGISTRO DE SIMULACIÓN Y GRUPOS", "📋 JOURNAL DE SIMULATION & GROUPES", "📋 LOG DE SIMULAÇÃO E GRUPOS", "📋 SİMÜLASYON GÜNLÜĞÜ VE GRUPLAR", "📋 SIMULATIELOG & GROEPEN", "📋 DZIENNIK SYMULACJI I GRUPY" },
        ["t2_btn_show_all"] = new[] { "📊 Alle Gruppen", "📊 All Groups", "📊 Todos los grupos", "📊 Tous les groupes", "📊 Todos os grupos", "📊 Tüm Gruplar", "📊 Alle groepen", "📊 Wszystkie grupy" },

        // Variable Editor
        ["var_all_cats"] = new[] { "Alle Kategorien", "All Categories", "Todas las categorías", "Toutes les catégories", "Todas as categorias", "Tüm Kategoriler", "Alle categorieën", "Wszystkie kategorie" },
        ["var_search_tip"] = new[] { "Nach Variablenname oder Beschreibung filtern", "Filter by variable name or description", "Filtrar por nombre de variable o descripción", "Filtrer par nom de variable ou description", "Filtrar por nome da variável ou descrição", "Değişken adına veya açıklamasına göre filtrele", "Filteren op variabelenaam of beschrijving", "Filtruj według nazwy zmiennej lub opisu" },
        ["var_btn_reload"] = new[] { "🔄 Live laden", "🔄 Reload Live", "🔄 Recargar", "🔄 Recharger", "🔄 Recarregar", "🔄 Yenile", "🔄 Herladen", "🔄 Odśwież" },
        ["var_list_title"] = new[] { "📋 STREAMER.BOT GLOBAL VARIABLES (LIVE)", "📋 STREAMER.BOT GLOBAL VARIABLES (LIVE)", "📋 VARIABLES GLOBALES DE STREAMER.BOT (LIVE)", "📋 VARIABLES GLOBALES STREAMER.BOT (LIVE)", "📋 VARIÁVEIS GLOBAIS DO STREAMER.BOT (LIVE)", "📋 STREAMER.BOT GENEL DEĞİŞKENLERİ (CANLI)", "📋 STREAMER.BOT GLOBALE VARIABELEN (LIVE)", "📋 ZMIENNE GLOBALNE STREAMER.BOT (LIVE)" },
        ["var_edit_title"] = new[] { "✏️ WERT KORRIGIEREN / LIVE SETZEN", "✏️ EDIT / SET LIVE VALUE", "✏️ EDITAR / ESTABLECER VALOR EN VIVO", "✏️ MODIFIER / DÉFINIR EN DIRECT", "✏️ EDITAR / DEFINIR VALOR AO VIVO", "✏️ DEĞERİ DÜZENLE / CANLI AYARLA", "✏️ WAARDE BEWERKEN / LIVE INSTELLEN", "✏️ EDYTUJ / USTAW NA ŻYWO" },
        ["var_select_hint"] = new[] { "Wähle links eine Variable aus.", "Select a variable on the left.", "Selecciona una variable a la izquierda.", "Sélectionnez une variable à gauche.", "Selecione uma variável à esquerda.", "Soldan bir değişken seçin.", "Selecteer links een variabele.", "Wybierz zmienną po lewej." },
        ["var_int_lbl"] = new[] { "Ganzzahl-Wert:", "Integer Value:", "Valor entero:", "Valeur entière :", "Valor inteiro:", "Tam Sayı Değeri:", "Geheel getal:", "Wartość całkowita:" },
        ["var_bool_lbl"] = new[] { "Status (Boolean):", "Status (Boolean):", "Estado (Booleano):", "Statut (Booléen) :", "Status (Booleano):", "Durum (Boolean):", "Status (Boolean):", "Status (Boolean):" },
        ["var_str_lbl"] = new[] { "Text-Wert:", "Text Value:", "Valor de texto:", "Valeur texte :", "Valor de texto:", "Metin Değeri:", "Tekstwaarde:", "Wartość tekstowa:" },
        ["var_btn_apply"] = new[] { "✅ Live setzen", "✅ Set Live", "✅ Aplicar", "✅ Appliquer", "✅ Aplicar", "✅ Uygula", "✅ Toepassen", "✅ Zastosuj" },
        ["var_btn_reset"] = new[] { "↺ Standard", "↺ Default", "↺ Predet.", "↺ Défaut", "↺ Padrão", "↺ Varsayılan", "↺ Standaard", "↺ Domyślna" },
        ["var_unset_tip"] = new[] { "Variable in Streamer.bot löschen (Unset)", "Delete variable in Streamer.bot (Unset)", "Eliminar variable en Streamer.bot (Unset)", "Supprimer la variable dans Streamer.bot (Unset)", "Excluir variável no Streamer.bot (Unset)", "Streamer.bot'ta değişkeni sil (Unset)", "Variabele verwijderen in Streamer.bot (Unset)", "Usuń zmienną w Streamer.bot (Unset)" },
        ["var_custom_title"] = new[] { "➕ Freie Global-Variable setzen", "➕ Set Custom Global Variable", "➕ Establecer variable global libre", "➕ Définir une variable globale libre", "➕ Definir variável global livre", "➕ Özel Genel Değişken Ayarla", "➕ Vrije globale variabele instellen", "➕ Ustaw dowolną zmienną globalną" },
        ["var_custom_apply"] = new[] { "Setzen", "Set", "Fijar", "Définir", "Definir", "Ayarla", "Instellen", "Ustaw" },
        ["var_status_reloaded"] = new[] { "🔄 Alle Live-Variablen frisch aus Streamer.bot geladen.", "🔄 Reloaded all live variables from Streamer.bot.", "🔄 Variables en vivo recargadas desde Streamer.bot.", "🔄 Variables en direct rechargées depuis Streamer.bot.", "🔄 Variáveis ao vivo recarregadas do Streamer.bot.", "🔄 Tüm canlı değişkenler Streamer.bot'tan yenilendi.", "🔄 Alle live-variabelen opnieuw geladen uit Streamer.bot.", "🔄 Przeładowano zmienne na żywo ze Streamer.bot." },
        ["var_status_applied"] = new[] { "✅ Live gesetzt: {0} = {1}", "✅ Set live: {0} = {1}", "✅ Aplicado: {0} = {1}", "✅ Défini : {0} = {1}", "✅ Definido: {0} = {1}", "✅ Ayarlandı: {0} = {1}", "✅ Ingesteld: {0} = {1}", "✅ Ustawiono: {0} = {1}" },

        // Tab 3: Language & Texts
        ["lang_lbl"] = new[] { "🌐 Aktive Sprache:", "🌐 Active Language:", "🌐 Idioma activo:", "🌐 Langue active :", "🌐 Idioma ativo:", "🌐 Aktif Dil:", "🌐 Actieve taal:", "🌐 Aktywny język:" },
        ["lang_btn_tpl"] = new[] { "📋 Vorlage in Custom übernehmen", "📋 Copy Template to Custom", "📋 Copiar plantilla a Custom", "📋 Copier modèle vers Custom", "📋 Copiar modelo para Custom", "📋 Şablonu Özele Kopyala", "📋 Sjabloon naar Custom kopiëren", "📋 Kopiuj szablon do Custom" },
        ["lang_btn_reset"] = new[] { "↺ Zurücksetzen", "↺ Reset", "↺ Restablecer", "↺ Réinitialiser", "↺ Redefinir", "↺ Sıfırla", "↺ Resetten", "↺ Resetuj" },
        ["lang_keys_title"] = new[] { "📝 NACHRICHTEN (12)", "📝 MESSAGES (12)", "📝 MENSAJES (12)", "📝 MESSAGES (12)", "📝 MENSAGENS (12)", "📝 MESAJLAR (12)", "📝 BERICHTEN (12)", "📝 WIADOMOŚCI (12)" },
        ["lang_editor_title"] = new[] { "Text bearbeiten:", "Edit text:", "Editar texto:", "Modifier le texte :", "Editar texto:", "Metni düzenle:", "Tekst bewerken:", "Edytuj tekst:" },
        ["lang_preview_title"] = new[] { "💬 LIVE-CHAT-VORSCHAU", "💬 LIVE CHAT PREVIEW", "💬 VISTA PREVIA DEL CHAT", "💬 APERÇU DU CHAT EN DIRECT", "💬 PRÉVIA DO CHAT AO VIVO", "💬 CANLI SOHBET ÖNİZLEMESİ", "💬 LIVE CHATVOORBEELD", "💬 PODGLĄD CZATU NA ŻYWO" },

        // Tab 4: Update & Channel
        ["upd_chan_title"] = new[] { "📡 UPDATE-KANAL & PRIVATES REPO", "📡 UPDATE CHANNEL & PRIVATE REPO", "📡 CANAL DE ACTUALIZACIÓN Y REPO", "📡 CANAL DE MISE À JOUR & DÉPÔT", "📡 CANAL DE ATUALIZAÇÃO E REPO", "📡 GÜNCELLEME KANALI VE ÖZEL DEPO", "📡 UPDATEKANAAL & PRIVÉ-REPO", "📡 KANAŁ AKTUALIZACJI I REPO" },
        ["upd_stable_radio"] = new[] { "📦 Stable (GitHub-Releases)", "📦 Stable (GitHub Releases)", "📦 Stable (Lanzamientos de GitHub)", "📦 Stable (Releases GitHub)", "📦 Stable (Releases do GitHub)", "📦 Stable (GitHub Sürümleri)", "📦 Stable (GitHub Releases)", "📦 Stable (Wydania GitHub)" },
        ["upd_stable_hint"] = new[] { "Stabile Releases von main.", "Stable releases from main.", "Versiones estables desde main.", "Versions stables depuis main.", "Versões estáveis do branch main.", "main dalından kararlı sürümler.", "Stabiele releases van main.", "Stabilne wydania z gałęzi main." },
        ["upd_dev_radio"] = new[] { "🧪 Dev / Beta (dev-Branch)", "🧪 Dev / Beta (dev branch)", "🧪 Dev / Beta (rama dev)", "🧪 Dev / Bêta (branche dev)", "🧪 Dev / Beta (branch dev)", "🧪 Dev / Beta (dev dalı)", "🧪 Dev / Beta (dev-branch)", "🧪 Dev / Beta (gałąź dev)" },
        ["upd_dev_hint"] = new[] { "Neueste Builds direkt vom dev-Branch.", "Latest builds directly from the dev branch.", "Últimas compilaciones directamente de la rama dev.", "Dernières versions directement depuis la branche dev.", "Compilações mais recentes diretamente do branch dev.", "Doğrudan dev dalından en yeni derlemeler.", "Nieuwste builds direct van de dev-branch.", "Najnowsze kompilacje bezpośrednio z gałęzi dev." },
        ["upd_auto_chk"] = new[] { "Automatisch auf Updates prüfen (alle 24h)", "Automatically check for updates (every 24h)", "Comprobar actualizaciones automáticamente (cada 24h)", "Vérifier automatiquement les mises à jour (toutes les 24h)", "Verificar atualizações automaticamente (a cada 24h)", "Güncellemeleri otomatik kontrol et (her 24 saatte)", "Automatisch controleren op updates (elke 24u)", "Automatycznie sprawdzaj aktualizacje (co 24h)" },
        ["upd_notify_chk"] = new[] { "Bei neuem Update im Twitch-Chat benachrichtigen", "Notify in Twitch chat when an update is available", "Notificar en el chat de Twitch si hay actualización", "Notifier dans le chat Twitch en cas de mise à jour", "Notificar no chat da Twitch quando houver atualização", "Yeni güncellemede Twitch sohbetinde bildir", "Melden in Twitch-chat bij een nieuwe update", "Powiadamiaj na czacie Twitch o nowej aktualizacji" },
        ["upd_tok_title"] = new[] { "🔑 GITHUB-TOKEN (OPTIONAL, DPAPI-VERSCHLÜSSELT)", "🔑 GITHUB TOKEN (OPTIONAL, DPAPI-ENCRYPTED)", "🔑 TOKEN DE GITHUB (OPCIONAL, CIFRADO DPAPI)", "🔑 JETON GITHUB (OPTIONNEL, CHIFFRÉ DPAPI)", "🔑 TOKEN GITHUB (OPCIONAL, CRIPTOGRAFADO DPAPI)", "🔑 GITHUB TOKENİ (İSTEĞE BAĞLI, DPAPI ŞİFRELİ)", "🔑 GITHUB-TOKEN (OPTIONEEL, DPAPI-VERSLEUTELD)", "🔑 TOKEN GITHUB (OPCJONALNY, SZYFROWANY DPAPI)" },
        ["upd_tok_save"] = new[] { "🔒 Token verschlüsselt speichern", "🔒 Save Encrypted Token", "🔒 Guardar token cifrado", "🔒 Enregistrer le jeton chiffré", "🔒 Salvar token criptografado", "🔒 Şifreli Tokeni Kaydet", "🔒 Token versleuteld opslaan", "🔒 Zapisz zaszyfrowany token" },
        ["upd_tok_clear"] = new[] { "🗑️ Entfernen", "🗑️ Remove", "🗑️ Eliminar", "🗑️ Supprimer", "🗑️ Remover", "🗑️ Kaldır", "🗑️ Verwijderen", "🗑️ Usuń" },
        ["upd_ctrl_title"] = new[] { "🚀 UPDATE-STEUERUNG", "🚀 UPDATE CONTROLS", "🚀 CONTROL DE ACTUALIZACIONES", "🚀 CONTRÔLE DES MISES À JOUR", "🚀 CONTROLE DE ATUALIZAÇÕES", "🚀 GÜNCELLEME KONTROLÜ", "🚀 UPDATEBEHEER", "🚀 STEROWANIE AKTUALIZACJĄ" },
        ["upd_installed_lbl"] = new[] { "Installierte Version:", "Installed Version:", "Versión instalada:", "Version installée :", "Versão instalada:", "Yüklü Sürüm:", "Geïnstalleerde versie:", "Zainstalowana wersja:" },
        ["upd_remote_checking"] = new[] { "Remote-Version: wird geprüft...", "Remote Version: checking...", "Versión remota: comprobando...", "Version distante : vérification...", "Versão remota: verificando...", "Uzak Sürüm: kontrol ediliyor...", "Remote versie: controleren...", "Wersja zdalna: sprawdzanie..." },
        ["upd_status_checking"] = new[] { "Automatischer Abgleich mit GitHub läuft...", "Syncing with GitHub...", "Sincronizando con GitHub...", "Synchronisation avec GitHub...", "Sincronizando com o GitHub...", "GitHub ile eşitleniyor...", "Synchroniseren met GitHub...", "Synchronizacja z GitHub..." },
        ["upd_btn_check"] = new[] { "🔍 Jetzt auf Updates prüfen", "🔍 Check for Updates Now", "🔍 Comprobar actualizaciones ahora", "🔍 Vérifier les mises à jour", "🔍 Verificar atualizações agora", "🔍 Şimdi Güncellemeleri Kontrol Et", "🔍 Nu op updates controleren", "🔍 Sprawdź aktualizacje teraz" },
        ["upd_btn_dl"] = new[] { "⬇️ Update herunterladen (update.sb)", "⬇️ Download Update (update.sb)", "⬇️ Descargar actualización (update.sb)", "⬇️ Télécharger la mise à jour (update.sb)", "⬇️ Baixar atualização (update.sb)", "⬇️ Güncellemeyi İndir (update.sb)", "⬇️ Update downloaden (update.sb)", "⬇️ Pobierz aktualizację (update.sb)" },
        ["upd_btn_rb"] = new[] { "⏪ Rollback auf letztes Stable-Release", "⏪ Rollback to Latest Stable Release", "⏪ Volver a la última versión Stable", "⏪ Revenir à la dernière version Stable", "⏪ Reverter para a última Stable", "⏪ Son Kararlı Sürüme Geri Dön", "⏪ Terugzetten naar laatste Stable", "⏪ Przywróć ostatnią wersję Stable" },
        ["upd_btn_open"] = new[] { "📂 Update-Ordner öffnen", "📂 Open Updates Folder", "📂 Abrir carpeta de actualizaciones", "📂 Ouvrir le dossier des mises à jour", "📂 Abrir pasta de atualizações", "📂 Güncelleme Klasörünü Aç", "📂 Updatemap openen", "📂 Otwórz folder aktualizacji" },
        ["upd_remote_unknown"] = new[] { "Remote-Version: unbekannt", "Remote Version: unknown", "Versión remota: desconocida", "Version distante : inconnue", "Versão remota: desconhecida", "Uzak Sürüm: bilinmiyor", "Remote versie: onbekend", "Wersja zdalna: nieznana" },
        ["upd_status_unknown"] = new[] { "Status unbekannt ({0})", "Status unknown ({0})", "Estado desconocido ({0})", "Statut inconnu ({0})", "Status desconhecido ({0})", "Durum bilinmiyor ({0})", "Status onbekend ({0})", "Status nieznany ({0})" },
        ["upd_status_outdated"] = new[] { "Update erforderlich! Neue Version auf GitHub verfügbar.", "Update required! New version available on GitHub.", "¡Actualización requerida! Nueva versión disponible en GitHub.", "Mise à jour requise ! Nouvelle version disponible sur GitHub.", "Atualização necessária! Nova versão disponível no GitHub.", "Güncelleme gerekli! GitHub'da yeni sürüm mevcut.", "Update vereist! Nieuwe versie beschikbaar op GitHub.", "Wymagana aktualizacja! Nowa wersja dostępna na GitHub." },
        ["upd_status_ok"] = new[] { "Aktuell — du nutzt die neueste Version.", "Up to date — you are running the latest version.", "Actualizado — usas la última versión.", "À jour — vous utilisez la dernière version.", "Atualizado — você está usando a versão mais recente.", "Güncel — en son sürümü kullanıyorsunuz.", "Up-to-date — je gebruikt de nieuwste versie.", "Aktualna — korzystasz z najnowszej wersji." },
        ["upd_dl_ready_title"] = new[] { "Update bereit", "Update Ready", "Actualización lista", "Mise à jour prête", "Atualização pronta", "Güncelleme Hazır", "Update gereed", "Aktualizacja gotowa" },
        ["upd_dl_ready_msg"] = new[] { "Update {0} gespeichert ({1}) & in Zwischenablage kopiert!\n\nIn Streamer.bot: Import → Strg+V → Overwrite Existing → Import.\n\nAlle Einstellungen wurden gespeichert und dieses Fenster wird jetzt automatisch geschlossen, damit der Import in Streamer.bot nicht hängt.", "Update {0} saved ({1}) & copied to clipboard!\n\nIn Streamer.bot: Import → Ctrl+V → Overwrite Existing → Import.\n\nAll settings have been saved and this window will now close automatically so the Streamer.bot import does not hang.", "¡Actualización {0} guardada ({1}) y copiada al portapapeles!\n\nEn Streamer.bot: Import → Ctrl+V → Overwrite Existing → Import.\n\nLos ajustes se guardaron y esta ventana se cerrará automáticamente.", "Mise à jour {0} enregistrée ({1}) et copiée dans le presse-papiers !\n\nDans Streamer.bot : Import → Ctrl+V → Overwrite Existing → Import.\n\nLes paramètres sont enregistrés et cette fenêtre va se fermer automatiquement.", "Atualização {0} salva ({1}) e copiada para a área de transferência!\n\nNo Streamer.bot: Import → Ctrl+V → Overwrite Existing → Import.\n\nTodas as configurações foram salvas e esta janela será fechada automaticamente.", "Güncelleme {0} kaydedildi ({1}) ve panoya kopyalandı!\n\nStreamer.bot'ta: Import → Ctrl+V → Overwrite Existing → Import.\n\nTüm ayarlar kaydedildi ve bu pencere şimdi otomatik olarak kapanacak.", "Update {0} opgeslagen ({1}) & naar klembord gekopieerd!\n\nIn Streamer.bot: Import → Ctrl+V → Overwrite Existing → Import.\n\nAlle instellingen zijn opgeslagen en dit venster sluit nu automatisch.", "Aktualizacja {0} zapisana ({1}) i skopiowana do schowka!\n\nW Streamer.bot: Import → Ctrl+V → Overwrite Existing → Import.\n\nUstawienia zostały zapisane, a okno zamknie się automatycznie." },
        ["upd_rb_ready_title"] = new[] { "Rollback bereit", "Rollback Ready", "Reversión lista", "Retour arrière prêt", "Reversão pronta", "Geri Dönüş Hazır", "Terugzetten gereed", "Przywracanie gotowe" },

        // Tab 5: System & Status
        ["sys_live_title"] = new[] { "📡 LIVE-STATUS & NOTFALL-STEUERUNG", "📡 LIVE STATUS & EMERGENCY CONTROLS", "📡 ESTADO EN VIVO Y CONTROL DE EMERGENCIA", "📡 STATUT EN DIRECT & URGENCE", "📡 STATUS AO VIVO E EMERGÊNCIA", "📡 CANLI DURUM VE ACİL KONTROL", "📡 LIVE STATUS & NOODBEHEER", "📡 STATUS NA ŻYWO I STEROWANIE AWARYJNE" },
        ["sys_badge_main"] = new[] { "HAUPTMENÜ", "MAIN MENU", "MENÚ PRINCIPAL", "MENU PRINCIPAL", "MENU PRINCIPAL", "ANA MENÜ", "HOOFDMENU", "MENU GŁÓWNE" },
        ["sys_btn_force_main"] = new[] { "🏠 Live auf Hauptmenü zurücksetzen", "🏠 Force Reset to Main Menu Live", "🏠 Restablecer al menú principal en vivo", "🏠 Réinitialiser au menu principal", "🏠 Redefinir para menu principal ao vivo", "🏠 Canlı Ana Menüye Sıfırla", "🏠 Live resetten naar hoofdmenu", "🏠 Przywróć menu główne na żywo" },
        ["sys_save_hint"] = new[] { "Hinweis: Änderungen werden nach Klick auf „Speichern“ sofort von allen laufenden Actions übernommen.", "Note: Changes take effect immediately for all running actions after clicking 'Save'.", "Nota: Los cambios se aplican inmediatamente tras hacer clic en 'Guardar'.", "Note : Les modifications s'appliquent immédiatement après avoir cliqué sur 'Enregistrer'.", "Nota: As alterações entram em vigor imediatamente após clicar em 'Salvar'.", "Not: Değişiklikler 'Kaydet'e tıkladıktan sonra tüm eylemlerde hemen geçerli olur.", "Let op: Wijzigingen worden direct actief na klikken op 'Opslaan'.", "Uwaga: Zmiany działają natychmiast po kliknięciu 'Zapisz'." },
        ["sys_diag_title"] = new[] { "🛠️ DIAGNOSE, DEBUG & ABLAGE", "🛠️ DIAGNOSTICS, DEBUG & STORAGE", "🛠️ DIAGNÓSTICO, DEBUG Y ALMACENAMIENTO", "🛠️ DIAGNOSTIC, DEBUG & STOCKAGE", "🛠️ DIAGNÓSTICO, DEBUG E ARMAZENAMENTO", "🛠️ TANILAMA, HATA AYIKLAMA VE DEPOLAMA", "🛠️ DIAGNOSE, DEBUG & OPSLAG", "🛠️ DIAGNOSTYKA, DEBUG I PLIKI" },
        ["sys_debug_chk"] = new[] { "Erweitertes Debug-Logging im Streamer.bot-Log aktivieren", "Enable verbose debug logging in Streamer.bot log", "Activar registro de depuración detallado en Streamer.bot", "Activer les logs de débogage détaillés dans Streamer.bot", "Ativar log de depuração detalhado no Streamer.bot", "Streamer.bot günlüğünde ayrıntılı hata ayıklamayı etkinleştir", "Uitgebreide debug-logging in Streamer.bot-log inschakelen", "Włącz szczegółowe logowanie debugowania w Streamer.bot" },
        ["sys_btn_plugin_dir"] = new[] { "📂 Plugin-Ordner", "📂 Plugin Folder", "📂 Carpeta Plugin", "📂 Dossier Plugin", "📂 Pasta do Plugin", "📂 Eklenti Klasörü", "📂 Pluginmap", "📂 Folder wtyczki" },
        ["sys_btn_data_dir"] = new[] { "📁 Data-Ordner", "📁 Data Folder", "📁 Carpeta Data", "📁 Dossier Data", "📁 Pasta Data", "📁 Veri Klasörü", "📁 Datamap", "📁 Folder Data" },
        ["sys_btn_backups_dir"] = new[] { "🗂️ Backups-Ordner", "🗂️ Backups Folder", "🗂️ Carpeta Backups", "🗂️ Dossier Backups", "🗂️ Pasta Backups", "🗂️ Yedekler Klasörü", "🗂️ Back-upmap", "🗂️ Folder kopii" },
        ["sys_btn_migrate"] = new[] { "📋 Legacy-Migration", "📋 Legacy Migration", "📋 Migración Legacy", "📋 Migration Legacy", "📋 Migração Legacy", "📋 Eski Veri Aktarımı", "📋 Legacy-migratie", "📋 Migracja Legacy" },
        ["sys_mig_title"] = new[] { "Legacy-Migration", "Legacy Migration", "Migración Legacy", "Migration Legacy", "Migração Legacy", "Eski Veri Aktarımı", "Legacy-migratie", "Migracja Legacy" },
        ["sys_mig_none_msg"] = new[] { "Für sbot_rewardmenu wurden keine alten Global-Variable-Settings gefunden.\n\nDeine aktuelle settings.json wurde nicht verändert.", "No legacy global variable settings were found for sbot_rewardmenu.\n\nYour current settings.json was not modified.", "No se encontraron ajustes heredados para sbot_rewardmenu.\n\nTu settings.json actual no se modificó.", "Aucun ancien paramètre trouvé pour sbot_rewardmenu.\n\nVotre settings.json actuel n'a pas été modifié.", "Nenhuma configuração legada encontrada para sbot_rewardmenu.\n\nSeu settings.json atual não foi alterado.", "sbot_rewardmenu için eski genel değişken ayarı bulunamadı.\n\nMevcut settings.json dosyanız değiştirilmedi.", "Geen oude legacy-instellingen gevonden voor sbot_rewardmenu.\n\nJe huidige settings.json is niet gewijzigd.", "Nie znaleziono starszych ustawień dla sbot_rewardmenu.\n\nTwój plik settings.json nie został zmieniony." },

        // Tab 6: Changelog
        ["chg_title"] = new[] { "📜 LETZTE FIXES & ÄNDERUNGEN (GITHUB)", "📜 LATEST FIXES & CHANGES (GITHUB)", "📜 ÚLTIMOS CAMBIOS Y CORRECCIONES (GITHUB)", "📜 DERNIERS CORRECTIFS & CHANGEMENTS (GITHUB)", "📜 ÚLTIMAS CORREÇÕES E ALTERAÇÕES (GITHUB)", "📜 SON DÜZELTMELER VE DEĞİŞİKLİKLER (GITHUB)", "📜 LAATSTE FIXES & WIJZIGINGEN (GITHUB)", "📜 OSTATNIE POPRAWKI I ZMIANY (GITHUB)" },
        ["chg_btn_dev"] = new[] { "🧪 Dev-Commits", "🧪 Dev Commits", "🧪 Commits Dev", "🧪 Commits Dev", "🧪 Commits Dev", "🧪 Dev Commitleri", "🧪 Dev-commits", "🧪 Commity Dev" },
        ["chg_btn_stable"] = new[] { "📦 Releases", "📦 Releases", "📦 Releases", "📦 Releases", "📦 Releases", "📦 Sürümler", "📦 Releases", "📦 Wydania" },
        ["chg_btn_refresh"] = new[] { "🔄 Aktualisieren", "🔄 Refresh", "🔄 Actualizar", "🔄 Actualiser", "🔄 Atualizar", "🔄 Yenile", "🔄 Vernieuwen", "🔄 Odśwież" },
        ["chg_btn_github"] = new[] { "🌐 Auf GitHub öffnen", "🌐 Open on GitHub", "🌐 Abrir en GitHub", "🌐 Ouvrir sur GitHub", "🌐 Abrir no GitHub", "🌐 GitHub'da Aç", "🌐 Openen op GitHub", "🌐 Otwórz na GitHub" },
        ["chg_meta_init"] = new[] { "Klicke auf „Aktualisieren“ oder wechsle die Ansicht, um die letzten Fixes aus GitHub zu laden.", "Click 'Refresh' or switch view to load the latest changes from GitHub.", "Haz clic en 'Actualizar' o cambia la vista para cargar cambios de GitHub.", "Cliquez sur 'Actualiser' ou changez de vue pour charger les changements GitHub.", "Clique em 'Atualizar' ou mude a visualização para carregar do GitHub.", "GitHub'dan son değişiklikleri yüklemek için 'Yenile'ye tıklayın.", "Klik op 'Vernieuwen' of wissel van weergave om GitHub-wijzigingen te laden.", "Kliknij 'Odśwież' lub zmień widok, aby załadować zmiany z GitHub." }
    };

    protected string UiText(string key, string lang)
    {
        if (string.IsNullOrEmpty(key)) return "";
        int idx = GetGuiLangIndex(ResolveGuiLanguage(lang));
        string[] row;
        if (GuiTexts.TryGetValue(key, out row) && row != null)
        {
            if (idx >= 0 && idx < row.Length && !string.IsNullOrEmpty(row[idx])) return row[idx];
            if (row.Length > 1 && !string.IsNullOrEmpty(row[1])) return row[1];
            if (row.Length > 0 && !string.IsNullOrEmpty(row[0])) return row[0];
        }
        return key;
    }

    protected string UiTextFmt(string key, string lang, params object[] args)
    {
        string tpl = UiText(key, lang);
        if (args == null || args.Length == 0) return tpl;
        try { return string.Format(CultureInfo.InvariantCulture, tpl, args); }
        catch { return tpl; }
    }

    private void ApplyGuiLanguageToTree(DependencyObject root, string uiLang)
    {
        if (root == null) return;
        FrameworkElement fe = root as FrameworkElement;
        if (fe != null && fe.Tag is string tagStr && tagStr.StartsWith("i18n:", StringComparison.Ordinal))
        {
            string spec = tagStr.Substring(5);
            string textKey = spec;
            string tipKey = null;
            int sep = spec.IndexOf("|tip:", StringComparison.Ordinal);
            if (sep >= 0)
            {
                textKey = spec.Substring(0, sep);
                tipKey = spec.Substring(sep + 5);
            }
            if (!string.IsNullOrEmpty(textKey))
            {
                string localized = UiText(textKey, uiLang);
                TextBlock tb = fe as TextBlock;
                if (tb != null) tb.Text = localized;
                else
                {
                    ContentControl cc = fe as ContentControl;
                    if (cc != null) cc.Content = localized;
                }
            }
            if (!string.IsNullOrEmpty(tipKey))
                fe.ToolTip = UiText(tipKey, uiLang);
        }

        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            DependencyObject dep = child as DependencyObject;
            if (dep != null)
                ApplyGuiLanguageToTree(dep, uiLang);
        }
    }

    private string GetStoredLanguageFast()
    {
        RewardMenuSettings s = GetLoadedSettings();
        if (s != null && !string.IsNullOrWhiteSpace(s.Language))
            return NormalizeLanguage(s.Language);
        return DetectSystemLanguage();
    }

    private string NormalizeLanguage(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return DetectSystemLanguage();
        string s = raw.Trim().ToLowerInvariant().Replace("_", "-");
        switch (s)
        {
            case "custom": return "custom";
            case "de": case "german": case "deutsch": return "de";
            case "en": case "english": return "en";
            case "es": case "spanish": return "es";
            case "fr": case "french": return "fr";
            case "pt": case "pt-br": case "ptbr": return "pt-br";
            case "tr": case "turkish": return "tr";
            case "nl": case "dutch": return "nl";
            case "pl": case "polish": return "pl";
            default: return "en";
        }
    }

    private string Msg(string key, string lang)
    {
        string norm = NormalizeLanguage(lang);
        if (norm == "custom")
        {
            RewardMenuSettings s = GetLoadedSettings();
            if (s != null && s.CustomMessages != null && s.CustomMessages.TryGetValue(key, out string cv) && !string.IsNullOrEmpty(cv))
                return cv;
            return GetBuiltInMessage(key, "en");
        }
        return GetBuiltInMessage(key, norm);
    }

    private string GetBuiltInMessage(string key, string lang)
    {
        if (lang == "de")
        {
            switch (key)
            {
                case "rmMsgMenuOpened": return "🎛️ Kanalpunkte-Menü geöffnet: %menu%";
                case "rmMsgReturnedMain": return "🏠 Zurück im Hauptmenü der Kanalpunkte.";
                case "rmMsgMenuNotFound": return "⚠️ Menü '%menu%' wurde nicht gefunden.";
                case "rmMsgPermissionDenied": return "❌ %user%, keine Berechtigung!";
                case "rmMsgUpdateAvailable": return "🔔 RewardMenu-Update verfügbar! Aktuell: v%currentVersion% → Neu: v%latestVersion% | %url%";
                case "rmMsgUpdateUpToDate": return "✅ RewardMenu ist aktuell (v%currentVersion%).";
                case "rmMsgUpdateCheckFailed": return "⚠️ Update-Prüfung fehlgeschlagen (v%currentVersion%).";
                case "rmMsgUpdateDenied": return "❌ %user%, nur der Broadcaster darf den Update-Check ausführen!";
                case "rmMsgUpdateDownloadSuccess": return "📦 Update v%latestVersion% gespeichert (%filePath%) & in die Zwischenablage kopiert!";
                case "rmMsgUpdateDownloadFileOnly": return "📦 Update v%latestVersion% gespeichert unter: %filePath%";
                case "rmMsgUpdateDownloadFailed": return "❌ Download von Update v%latestVersion% fehlgeschlagen.";
                case "rmMsgUpdateDownloadDenied": return "❌ %user%, nur der Broadcaster darf das Update herunterladen!";
            }
        }
        // English & international default fallback
        switch (key)
        {
            case "rmMsgMenuOpened": return "🎛️ Channel Points submenu opened: %menu%";
            case "rmMsgReturnedMain": return "🏠 Returned to Channel Points main menu.";
            case "rmMsgMenuNotFound": return "⚠️ Menu '%menu%' not found.";
            case "rmMsgPermissionDenied": return "❌ %user%, permission denied!";
            case "rmMsgUpdateAvailable": return "🔔 RewardMenu update available! Current: v%currentVersion% → Latest: v%latestVersion% | %url%";
            case "rmMsgUpdateUpToDate": return "✅ RewardMenu is up to date (v%currentVersion%).";
            case "rmMsgUpdateCheckFailed": return "⚠️ Update check failed (v%currentVersion%).";
            case "rmMsgUpdateDenied": return "❌ %user%, only the broadcaster can run the update check!";
            case "rmMsgUpdateDownloadSuccess": return "📦 Update v%latestVersion% saved (%filePath%) & copied to clipboard!";
            case "rmMsgUpdateDownloadFileOnly": return "📦 Update v%latestVersion% saved to: %filePath%";
            case "rmMsgUpdateDownloadFailed": return "❌ Failed to download update v%latestVersion%.";
            case "rmMsgUpdateDownloadDenied": return "❌ %user%, only the broadcaster can download updates!";
            default: return "";
        }
    }

    // =========================================================================
    // NATIVE WPF + XAML DARK-MODE SETTINGS GUI & INTERACTIVE SIMULATOR
    // =========================================================================
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private void ApplyDarkTitleBar(IntPtr handle)
    {
        try
        {
            if (handle == IntPtr.Zero) return;
            int useDark = 1;
            if (DwmSetWindowAttribute(handle, 20, ref useDark, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, 19, ref useDark, sizeof(int));
        }
        catch { }
    }

    private ImageSource CreateRewardMenuWindowIcon()
    {
        try
        {
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRoundedRectangle(
                    new SolidColorBrush(Color.FromRgb(28, 28, 35)),
                    new Pen(new SolidColorBrush(Color.FromRgb(145, 70, 255)), 2.0),
                    new Rect(2, 2, 28, 28), 6, 6);

                var purpleBrush = new SolidColorBrush(Color.FromRgb(169, 112, 255));
                var goldBrush = new SolidColorBrush(Color.FromRgb(250, 204, 21));
                dc.DrawRoundedRectangle(goldBrush, null, new Rect(7, 9, 18, 3.2), 1.5, 1.5);
                dc.DrawRoundedRectangle(purpleBrush, null, new Rect(7, 14.5, 18, 3.2), 1.5, 1.5);
                dc.DrawRoundedRectangle(purpleBrush, null, new Rect(7, 20, 12, 3.2), 1.5, 1.5);
            }
            var bmp = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private void RunSettingsGuiThread()
    {
        try
        {
            Window win = BuildSettingsWindow();
            lock (UiLock) { ActiveSettingsWindow = win; }
            win.Closed += delegate
            {
                lock (UiLock) { if (ActiveSettingsWindow == win) ActiveSettingsWindow = null; }
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            };
            win.Show();
            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            CPH.LogError($"{LogTag} WPF Settings GUI error: {SanitizeLogText(ex.Message)}");
        }
    }

    private class PluginVarDescriptor
    {
        public string Key { get; set; }
        public string Category { get; set; }
        public string Type { get; set; } // "int", "long", "bool", "string"
        public string DefaultValue { get; set; }
        public string Description { get; set; }
        public bool Persisted { get; set; }

        public PluginVarDescriptor(string key, string category, string type, string defaultValue, string description, bool persisted = true)
        {
            Key = key;
            Category = category;
            Type = type;
            DefaultValue = defaultValue;
            Description = description;
            Persisted = persisted;
        }
    }

    private PluginVarDescriptor[] GetKnownPluginVariables()
    {
        return new PluginVarDescriptor[]
        {
            new PluginVarDescriptor(VarActiveMenuId, "Menü-Status", "string", "", "ID des aktuell aktiven Channel-Point-Menüs"),
            new PluginVarDescriptor(VarLastSwitchIso, "Menü-Status", "string", "", "Zeitpunkt des letzten Menüwechsels (ISO-8601 UTC)"),
            new PluginVarDescriptor(VarLanguage, "Menü-Status", "string", "de", "Gespeicherte Sprache (Legacy / Sync)"),
            new PluginVarDescriptor(VarScriptVersion, "Updater & System", "string", ScriptVersion, "Installierte Script-Version"),
            new PluginVarDescriptor(VarUpdateChannel, "Updater & System", "string", DefaultUpdateChannel, "Aktiver Update-Kanal (stable / dev)"),
            new PluginVarDescriptor(VarInstalledDevSha, "Updater & System", "string", "", "Installierter Dev-Commit-SHA"),
            new PluginVarDescriptor(VarLatestDevSha, "Updater & System", "string", "", "Aktuellster Dev-Commit-SHA auf GitHub"),
            new PluginVarDescriptor(VarLatestVersion, "Updater & System", "string", "", "Zuletzt ermittelte Zielversion"),
            new PluginVarDescriptor(VarUpdateAvailable, "Updater & System", "string", "false", "Update verfügbar (true / false)"),
            new PluginVarDescriptor(VarLastUpdateCheckIso, "Updater & System", "string", "", "Letzte Update-Prüfung (ISO-8601 UTC)"),
            new PluginVarDescriptor(VarLastManualUpdateIso, "Updater & System", "string", "", "Letzte manuelle Update-Prüfung")
        };
    }

    private string ReadLivePluginVariable(string key, string type, bool persisted)
    {
        if (string.IsNullOrWhiteSpace(key)) return "";
        try
        {
            if (string.Equals(type, "int", StringComparison.OrdinalIgnoreCase))
                return CPH.GetGlobalVar<int>(key, persisted).ToString(CultureInfo.InvariantCulture);
            if (string.Equals(type, "long", StringComparison.OrdinalIgnoreCase))
                return CPH.GetGlobalVar<long>(key, persisted).ToString(CultureInfo.InvariantCulture);
            if (string.Equals(type, "bool", StringComparison.OrdinalIgnoreCase))
                return CPH.GetGlobalVar<bool>(key, persisted) ? "true" : "false";
            object rawObj = CPH.GetGlobalVar<object>(key, persisted);
            return rawObj != null ? rawObj.ToString() : "";
        }
        catch
        {
            return "";
        }
    }

    private bool WriteLivePluginVariable(string key, string type, string rawValue, bool persisted, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(key))
        {
            error = "Variablenname darf nicht leer sein.";
            return false;
        }
        string cleanKey = key.Trim();
        try
        {
            if (string.Equals(type, "int", StringComparison.OrdinalIgnoreCase))
            {
                int parsedInt;
                if (!int.TryParse((rawValue ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedInt))
                {
                    error = "Ungültige Ganzzahl für '" + cleanKey + "'.";
                    return false;
                }
                CPH.SetGlobalVar(cleanKey, parsedInt, persisted);
                return true;
            }
            if (string.Equals(type, "long", StringComparison.OrdinalIgnoreCase))
            {
                long parsedLong;
                if (!long.TryParse((rawValue ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedLong))
                {
                    error = "Ungültige Ganzzahl (long) für '" + cleanKey + "'.";
                    return false;
                }
                CPH.SetGlobalVar(cleanKey, parsedLong, persisted);
                return true;
            }
            if (string.Equals(type, "bool", StringComparison.OrdinalIgnoreCase))
            {
                string trimmed = (rawValue ?? "").Trim();
                bool parsedBool = string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ||
                                  trimmed == "1" ||
                                  string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(trimmed, "on", StringComparison.OrdinalIgnoreCase);
                CPH.SetGlobalVar(cleanKey, parsedBool, persisted);
                return true;
            }
            CPH.SetGlobalVar(cleanKey, rawValue ?? "", persisted);
            return true;
        }
        catch (Exception ex)
        {
            error = SanitizeLogText(ex.Message);
            return false;
        }
    }

    private string BuildSettingsXaml()
    {
        return @"<Window xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        Title=""Reward Menu Controller""
        Width=""1120"" Height=""730"" MinWidth=""1020"" MinHeight=""660""
        WindowStartupLocation=""CenterScreen""
        Background=""#1C1C23"" Foreground=""#F0F0F8"" FontFamily=""Segoe UI"" FontSize=""13"">
  <Window.Resources>
    <SolidColorBrush x:Key=""BgBar"" Color=""#16161C""/>
    <SolidColorBrush x:Key=""BgNav"" Color=""#191920""/>
    <SolidColorBrush x:Key=""BgCard"" Color=""#23232D""/>
    <SolidColorBrush x:Key=""BgInput"" Color=""#17171E""/>
    <SolidColorBrush x:Key=""BorderSubtle"" Color=""#323242""/>
    <SolidColorBrush x:Key=""BorderInput"" Color=""#3A3A4C""/>
    <SolidColorBrush x:Key=""TextMuted"" Color=""#9A9AB0""/>

    <Style x:Key=""CardStyle"" TargetType=""Border"">
      <Setter Property=""Background"" Value=""{StaticResource BgCard}""/>
      <Setter Property=""BorderBrush"" Value=""{StaticResource BorderSubtle}""/>
      <Setter Property=""BorderThickness"" Value=""1""/>
      <Setter Property=""CornerRadius"" Value=""8""/>
      <Setter Property=""Padding"" Value=""16,14""/>
    </Style>
    <Style x:Key=""CardTitleStyle"" TargetType=""TextBlock"">
      <Setter Property=""Foreground"" Value=""#D7C2FF""/>
      <Setter Property=""FontWeight"" Value=""Bold""/>
      <Setter Property=""FontSize"" Value=""12.5""/>
      <Setter Property=""Margin"" Value=""0,0,0,8""/>
    </Style>
    <Style x:Key=""HintStyle"" TargetType=""TextBlock"">
      <Setter Property=""Foreground"" Value=""{StaticResource TextMuted}""/>
      <Setter Property=""FontSize"" Value=""11.5""/>
      <Setter Property=""TextWrapping"" Value=""Wrap""/>
    </Style>
    <Style x:Key=""DarkTextBox"" TargetType=""TextBox"">
      <Setter Property=""Background"" Value=""{StaticResource BgInput}""/>
      <Setter Property=""Foreground"" Value=""#F4F4FC""/>
      <Setter Property=""CaretBrush"" Value=""#A970FF""/>
      <Setter Property=""BorderBrush"" Value=""{StaticResource BorderInput}""/>
      <Setter Property=""BorderThickness"" Value=""1""/>
      <Setter Property=""Padding"" Value=""8,5""/>
      <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""TextBox"">
            <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""5"">
              <ScrollViewer x:Name=""PART_ContentHost"" Margin=""0""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#9146FF""/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key=""DarkButton"" TargetType=""Button"">
      <Setter Property=""Background"" Value=""#2A2A38""/>
      <Setter Property=""Foreground"" Value=""#ECECF5""/>
      <Setter Property=""BorderBrush"" Value=""#424256""/>
      <Setter Property=""BorderThickness"" Value=""1""/>
      <Setter Property=""Padding"" Value=""12,7""/>
      <Setter Property=""FontWeight"" Value=""SemiBold""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" CornerRadius=""6"" Padding=""{TemplateBinding Padding}"">
              <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True"">
                <Setter TargetName=""bd"" Property=""Background"" Value=""#353548""/>
                <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#5A5A74""/>
              </Trigger>
              <Trigger Property=""IsEnabled"" Value=""False""><Setter Property=""Opacity"" Value=""0.5""/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key=""PrimaryButton"" TargetType=""Button"" BasedOn=""{StaticResource DarkButton}"">
      <Setter Property=""Background"" Value=""#9146FF""/>
      <Setter Property=""BorderBrush"" Value=""#A970FF""/>
      <Setter Property=""Foreground"" Value=""#FFFFFF""/>
    </Style>
    <Style x:Key=""GreenButton"" TargetType=""Button"" BasedOn=""{StaticResource DarkButton}"">
      <Setter Property=""Background"" Value=""#153827""/>
      <Setter Property=""BorderBrush"" Value=""#22C55E""/>
      <Setter Property=""Foreground"" Value=""#86EFAC""/>
    </Style>
    <Style x:Key=""AmberButton"" TargetType=""Button"" BasedOn=""{StaticResource DarkButton}"">
      <Setter Property=""Background"" Value=""#2E2414""/>
      <Setter Property=""BorderBrush"" Value=""#F59E0B""/>
      <Setter Property=""Foreground"" Value=""#FCD34D""/>
    </Style>
    <Style x:Key=""DangerButton"" TargetType=""Button"" BasedOn=""{StaticResource DarkButton}"">
      <Setter Property=""Background"" Value=""#36191F""/>
      <Setter Property=""BorderBrush"" Value=""#8E2A36""/>
      <Setter Property=""Foreground"" Value=""#F87171""/>
    </Style>
    <Style x:Key=""NavButton"" TargetType=""Button"">
      <Setter Property=""Background"" Value=""Transparent""/>
      <Setter Property=""Foreground"" Value=""#9A9AB0""/>
      <Setter Property=""BorderBrush"" Value=""Transparent""/>
      <Setter Property=""BorderThickness"" Value=""0,0,0,3""/>
      <Setter Property=""Padding"" Value=""13,10""/>
      <Setter Property=""FontSize"" Value=""13""/>
      <Setter Property=""FontWeight"" Value=""Medium""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"" Padding=""{TemplateBinding Padding}"">
              <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType=""CheckBox"">
      <Setter Property=""Foreground"" Value=""#E8E8F4""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""CheckBox"">
            <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
              <Border x:Name=""box"" Width=""16"" Height=""16"" CornerRadius=""4"" Background=""#17171E"" BorderBrush=""#4A4A62"" BorderThickness=""1.5"" Margin=""0,0,8,0"" VerticalAlignment=""Center"">
                <TextBlock x:Name=""chk"" Text=""✓"" Foreground=""#FFFFFF"" FontSize=""11"" FontWeight=""Bold"" HorizontalAlignment=""Center"" VerticalAlignment=""Center"" Visibility=""Collapsed""/>
              </Border>
              <ContentPresenter VerticalAlignment=""Center""/>
            </StackPanel>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsChecked"" Value=""True"">
                <Setter TargetName=""box"" Property=""Background"" Value=""#9146FF""/>
                <Setter TargetName=""box"" Property=""BorderBrush"" Value=""#A970FF""/>
                <Setter TargetName=""chk"" Property=""Visibility"" Value=""Visible""/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType=""RadioButton"">
      <Setter Property=""Foreground"" Value=""#F0F0F8""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""RadioButton"">
            <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
              <Border x:Name=""outer"" Width=""16"" Height=""16"" CornerRadius=""8"" Background=""#17171E"" BorderBrush=""#50506A"" BorderThickness=""1.5"" Margin=""0,0,8,0"" VerticalAlignment=""Center"">
                <Ellipse x:Name=""dot"" Width=""7"" Height=""7"" Fill=""#A970FF"" Visibility=""Collapsed""/>
              </Border>
              <ContentPresenter VerticalAlignment=""Center""/>
            </StackPanel>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsChecked"" Value=""True"">
                <Setter TargetName=""outer"" Property=""BorderBrush"" Value=""#9146FF""/>
                <Setter TargetName=""dot"" Property=""Visibility"" Value=""Visible""/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType=""ComboBoxItem"">
      <Setter Property=""Background"" Value=""#1C1C26""/>
      <Setter Property=""Foreground"" Value=""#F0F0F8""/>
      <Setter Property=""Padding"" Value=""10,6""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""ComboBoxItem"">
            <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" Padding=""{TemplateBinding Padding}""><ContentPresenter/></Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsHighlighted"" Value=""True""><Setter TargetName=""bd"" Property=""Background"" Value=""#342652""/></Trigger>
              <Trigger Property=""IsSelected"" Value=""True""><Setter TargetName=""bd"" Property=""Background"" Value=""#9146FF""/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key=""DarkComboBox"" TargetType=""ComboBox"">
      <Setter Property=""Background"" Value=""#17171E""/>
      <Setter Property=""MinHeight"" Value=""32""/>
      <Setter Property=""Foreground"" Value=""#F4F4FC""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""ComboBox"">
            <Grid MinHeight=""32"">
              <ToggleButton Focusable=""False"" IsChecked=""{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"" ClickMode=""Press"">
                <ToggleButton.Template>
                  <ControlTemplate TargetType=""ToggleButton"">
                    <Border Background=""#17171E"" BorderBrush=""#3A3A4C"" BorderThickness=""1"" CornerRadius=""5"">
                      <DockPanel><TextBlock DockPanel.Dock=""Right"" Text=""▾"" Foreground=""#A970FF"" VerticalAlignment=""Center"" Margin=""0,0,10,0""/><Border/></DockPanel>
                    </Border>
                  </ControlTemplate>
                </ToggleButton.Template>
              </ToggleButton>
              <ContentPresenter IsHitTestVisible=""False"" Content=""{TemplateBinding SelectionBoxItem}"" Margin=""10,0,26,0"" VerticalAlignment=""Center""/>
              <Popup Name=""Popup"" Placement=""Bottom"" IsOpen=""{TemplateBinding IsDropDownOpen}"" AllowsTransparency=""True"" Focusable=""False"">
                <Border Background=""#1C1C26"" BorderBrush=""#4A4A62"" BorderThickness=""1"" CornerRadius=""6"" Margin=""0,3,0,0"" MinWidth=""{TemplateBinding ActualWidth}"" MaxHeight=""240"">
                  <ScrollViewer VerticalScrollBarVisibility=""Auto""><StackPanel IsItemsHost=""True""/></ScrollViewer>
                </Border>
              </Popup>
            </Grid>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType=""ListBoxItem"">
      <Setter Property=""Background"" Value=""Transparent""/>
      <Setter Property=""Foreground"" Value=""#DCDCEB""/>
      <Setter Property=""Padding"" Value=""8,6""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""ListBoxItem"">
            <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" CornerRadius=""4"" Padding=""{TemplateBinding Padding}"" Margin=""2,1""><ContentPresenter/></Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""bd"" Property=""Background"" Value=""#28243A""/></Trigger>
              <Trigger Property=""IsSelected"" Value=""True""><Setter TargetName=""bd"" Property=""Background"" Value=""#3A2662""/><Setter Property=""Foreground"" Value=""#FFFFFF""/><Setter Property=""FontWeight"" Value=""SemiBold""/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType=""ScrollBar"">
      <Setter Property=""Width"" Value=""8""/>
      <Setter Property=""MinWidth"" Value=""8""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""ScrollBar"">
            <Grid Background=""#15151C"">
              <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
                <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType=""Thumb""><Border Background=""#3A3A50"" CornerRadius=""4"" Margin=""1""/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
              </Track>
            </Grid>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </Window.Resources>

  <DockPanel LastChildFill=""True"">
    <!-- HEADER -->
    <Border DockPanel.Dock=""Top"" Background=""{StaticResource BgBar}"" BorderBrush=""{StaticResource BorderSubtle}"" BorderThickness=""0,0,0,1"" Padding=""18,10"">
      <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
        <TextBlock Tag=""i18n:hdr_title"" Text=""🎛️ Reward Menu Controller"" FontSize=""15"" FontWeight=""Bold"" Foreground=""#F5F5FF"" VerticalAlignment=""Center""/>
        <Border Background=""#2E2248"" BorderBrush=""#6B3FA0"" BorderThickness=""1"" CornerRadius=""10"" Padding=""9,2"" Margin=""12,0,0,0"" VerticalAlignment=""Center"">
          <TextBlock x:Name=""TxtVerBadge"" Text=""v1.0.0-dev"" Foreground=""#C49BFF"" FontSize=""11"" FontWeight=""Bold""/>
        </Border>
        <Border x:Name=""BdChanBadge"" Background=""#3A2B12"" BorderBrush=""#B47409"" BorderThickness=""1"" CornerRadius=""10"" Padding=""9,2"" Margin=""8,0,0,0"" VerticalAlignment=""Center"">
          <TextBlock x:Name=""TxtChanBadge"" Text=""CHANNEL: DEV"" Foreground=""#FBBF24"" FontSize=""11"" FontWeight=""Bold""/>
        </Border>
      </StackPanel>
    </Border>

    <!-- NAV TABS -->
    <Border DockPanel.Dock=""Top"" Background=""{StaticResource BgNav}"" BorderBrush=""{StaticResource BorderSubtle}"" BorderThickness=""0,0,0,1"" Padding=""12,0"">
      <StackPanel Orientation=""Horizontal"">
        <Button x:Name=""NavBtn0"" Tag=""i18n:nav_0"" Content=""1. Menüs &amp; Struktur"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn1"" Tag=""i18n:nav_1"" Content=""2. Menü-Simulator"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn2"" Tag=""i18n:nav_2"" Content=""3. Sprache &amp; Texte"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn3"" Tag=""i18n:nav_3"" Content=""4. Update &amp; Kanal"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn4"" Tag=""i18n:nav_4"" Content=""5. System &amp; Status"" Style=""{StaticResource NavButton}""/>
        <Button x:Name=""NavBtn5"" Tag=""i18n:nav_5"" Content=""6. Changelog"" Style=""{StaticResource NavButton}""/>
      </StackPanel>
    </Border>

    <!-- FOOTER -->
    <Border DockPanel.Dock=""Bottom"" Background=""{StaticResource BgBar}"" BorderBrush=""{StaticResource BorderSubtle}"" BorderThickness=""0,1,0,0"" Padding=""18,10"">
      <Grid>
        <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
        <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
          <Ellipse Width=""8"" Height=""8"" Fill=""#22C55E"" Margin=""0,0,8,0""/>
          <TextBlock x:Name=""TxtStatus"" Text=""Bereit"" Foreground=""{StaticResource TextMuted}"" FontSize=""12"" VerticalAlignment=""Center""/>
        </StackPanel>
        <StackPanel Grid.Column=""1"" Orientation=""Horizontal"">
          <Button x:Name=""BtnDefaults"" Tag=""i18n:btn_defaults"" Content=""↺ Standardwerte"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,0"" MinWidth=""125""/>
          <Button x:Name=""BtnCancel"" Tag=""i18n:btn_close"" Content=""Schließen"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,0""/>
          <Button x:Name=""BtnSave"" Tag=""i18n:btn_save"" Content=""💾 Speichern"" Style=""{StaticResource PrimaryButton}"" MinWidth=""125""/>
        </StackPanel>
      </Grid>
    </Border>

    <!-- CONTENT -->
    <Grid Margin=""18,16"">
      <!-- TAB 1: MENÜS & STRUKTUR -->
      <Grid x:Name=""TabPanel0"" Visibility=""Visible"">
        <Grid.RowDefinitions>
          <RowDefinition Height=""Auto""/>
          <RowDefinition Height=""12""/>
          <RowDefinition Height=""*""/>
        </Grid.RowDefinitions>

        <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""12,8"">
          <StackPanel Orientation=""Horizontal"">
            <Button x:Name=""Tab1SubBtn0"" Tag=""i18n:subtab_general"" Content=""⚙️ Allgemein"" Style=""{StaticResource DarkButton}"" Margin=""0,0,8,0"" Padding=""14,6""/>
            <Button x:Name=""Tab1SubBtn1"" Tag=""i18n:subtab_vars"" Content=""🔧 Erweitert (Variablen)"" Style=""{StaticResource DarkButton}"" Padding=""14,6""/>
          </StackPanel>
        </Border>

        <!-- TAB 1 SUBMENÜ 0: ALLGEMEIN -->
        <Grid x:Name=""Tab1SubPanel0"" Grid.Row=""2"" Visibility=""Visible"">
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width=""410""/>
          <ColumnDefinition Width=""16""/>
          <ColumnDefinition Width=""*""/>
        </Grid.ColumnDefinitions>

        <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"">
          <DockPanel LastChildFill=""True"">
            <StackPanel DockPanel.Dock=""Top"">
              <DockPanel Margin=""0,0,0,6"">
                <TextBlock Tag=""i18n:t1_main_title"" Text=""🏠 HAUPTMENÜ &amp; OPTIONEN"" Style=""{StaticResource CardTitleStyle}"" Margin=""0"" VerticalAlignment=""Center""/>
                <Button x:Name=""BtnRefreshRewards"" Tag=""i18n:t1_btn_load_rewards"" DockPanel.Dock=""Right"" Content=""🔄 Rewards laden"" Style=""{StaticResource PrimaryButton}"" Padding=""8,3"" HorizontalAlignment=""Right""/>
              </DockPanel>
              <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,8""/>
              <CheckBox x:Name=""ChkEnabled"" Tag=""i18n:t1_chk_enabled"" Content=""Reward-Menü-Controller aktivieren"" Margin=""0,0,0,8""/>

              <TextBlock Tag=""i18n:t1_main_groups_lbl"" Text=""Hauptmenü-Gruppen (kommagetrennt)"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,2""/>
              <Grid Margin=""0,0,0,4"">
                <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""6""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
                <ComboBox x:Name=""CmbPickMainGroup"" Grid.Column=""0"" Style=""{StaticResource DarkComboBox}""/>
                <Button x:Name=""BtnAddMainGroup"" Tag=""i18n:t1_btn_add_group"" Grid.Column=""2"" Content=""+ Gruppe"" Style=""{StaticResource DarkButton}"" Padding=""8,4""/>
              </Grid>
              <TextBox x:Name=""TxtMainGroups"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,8""/>

              <TextBlock Tag=""i18n:t1_main_titles_lbl"" Text=""Zusätzliche Haupt-Titel (optional)"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,2""/>
              <TextBox x:Name=""TxtMainTitles"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,8""/>

              <TextBlock Tag=""i18n:t1_back_title_lbl"" Text=""Zurück-Button Reward-Titel"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,2""/>
              <Grid Margin=""0,0,0,4"">
                <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""6""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
                <ComboBox x:Name=""CmbPickBackReward"" Grid.Column=""0"" Style=""{StaticResource DarkComboBox}""/>
                <Button x:Name=""BtnSetBackReward"" Tag=""i18n:t1_btn_apply_item"" Grid.Column=""2"" Content=""Übernehmen"" Style=""{StaticResource DarkButton}"" Padding=""8,4""/>
              </Grid>
              <TextBox x:Name=""TxtBackTitle"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,8""/>

              <CheckBox x:Name=""ChkOnlyOwned"" Tag=""i18n:t1_chk_owned"" Content=""Nur Streamer.bot-Rewards (IsOurs) schalten"" Margin=""0,0,0,5""/>
              <CheckBox x:Name=""ChkOnlyKnown"" Tag=""i18n:t1_chk_known"" Content=""Unbekannte/fremde Rewards unberührt lassen"" Margin=""0,0,0,5""/>
              <CheckBox x:Name=""ChkNotifySwitch"" Tag=""i18n:t1_chk_notify"" Content=""Menüwechsel im Twitch-Chat melden"" Margin=""0,0,0,5""/>
              <CheckBox x:Name=""ChkAutoRefund"" Tag=""i18n:t1_chk_refund"" Content=""Navigations-Rewards (Menü/Zurück) erstatten"" Margin=""0,0,0,8""/>

              <Grid Margin=""0,0,0,8"">
                <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""80""/></Grid.ColumnDefinitions>
                <StackPanel VerticalAlignment=""Center"">
                  <TextBlock Tag=""i18n:t1_delay_lbl"" Text=""Aktivierungs-Pause (ms)"" FontSize=""12""/>
                  <TextBlock Tag=""i18n:t1_delay_hint"" Text=""Reihenfolge-Abstand beim Einschalten (0–2000)"" Style=""{StaticResource HintStyle}""/>
                </StackPanel>
                <TextBox x:Name=""TxtEnableDelayMs"" Grid.Column=""1"" Style=""{StaticResource DarkTextBox}"" TextAlignment=""Right"" VerticalAlignment=""Center""/>
              </Grid>

              <DockPanel Margin=""0,2,0,6"">
                <TextBlock Tag=""i18n:t1_submenus_title"" Text=""📂 SUBMENÜS"" Style=""{StaticResource CardTitleStyle}"" Margin=""0"" VerticalAlignment=""Center""/>
                <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"">
                  <Button x:Name=""BtnAddSub"" Tag=""i18n:t1_btn_new_sub"" Content=""+ Neu"" Style=""{StaticResource PrimaryButton}"" Padding=""8,3"" Margin=""0,0,6,0""/>
                  <Button x:Name=""BtnDelSub"" Content=""🗑️"" Style=""{StaticResource DangerButton}"" Padding=""8,3""/>
                </StackPanel>
              </DockPanel>
            </StackPanel>
            <ListBox x:Name=""ListSubmenus"" Background=""#17171E"" Foreground=""#E8E8F4"" BorderBrush=""#323242"" BorderThickness=""1""/>
          </DockPanel>
        </Border>

        <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
          <DockPanel LastChildFill=""False"">
            <ScrollViewer DockPanel.Dock=""Top"" VerticalScrollBarVisibility=""Auto"">
              <StackPanel Margin=""0,0,4,0"">
                <TextBlock Tag=""i18n:t1_sub_edit_title"" Text=""✏️ SUBMENÜ BEARBEITEN"" Style=""{StaticResource CardTitleStyle}""/>
                <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,10""/>

                <Grid Margin=""0,0,0,8"">
                  <Grid.ColumnDefinitions><ColumnDefinition Width=""170""/><ColumnDefinition Width=""12""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
                  <StackPanel Grid.Column=""0""><TextBlock Tag=""i18n:t1_sub_id_lbl"" Text=""Menü-ID (eindeutig)"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,2""/><TextBox x:Name=""TxtSubId"" Style=""{StaticResource DarkTextBox}"" FontFamily=""Consolas""/></StackPanel>
                  <StackPanel Grid.Column=""2""><TextBlock Tag=""i18n:t1_sub_name_lbl"" Text=""Anzeigename"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,2""/><TextBox x:Name=""TxtSubName"" Style=""{StaticResource DarkTextBox}""/></StackPanel>
                </Grid>

                <TextBlock Tag=""i18n:t1_sub_entry_lbl"" Text=""Eintritts-Reward Titel (welcher Twitch-Reward öffnet dieses Submenü?)"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,2""/>
                <Grid Margin=""0,0,0,4"">
                  <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""8""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
                  <ComboBox x:Name=""CmbPickSubEntry"" Grid.Column=""0"" Style=""{StaticResource DarkComboBox}""/>
                  <Button x:Name=""BtnSetSubEntry"" Tag=""i18n:t1_btn_apply_item"" Grid.Column=""2"" Content=""Übernehmen"" Style=""{StaticResource DarkButton}"" Padding=""10,4""/>
                </Grid>
                <TextBox x:Name=""TxtSubEntry"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,8""/>

                <TextBlock Tag=""i18n:t1_sub_groups_lbl"" Text=""Ziel-Gruppen im Submenü (kommagetrennt, z. B. [OCARINA])"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,2""/>
                <Grid Margin=""0,0,0,4"">
                  <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""8""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
                  <ComboBox x:Name=""CmbPickSubGroup"" Grid.Column=""0"" Style=""{StaticResource DarkComboBox}""/>
                  <Button x:Name=""BtnAddSubGroup"" Tag=""i18n:t1_btn_add_group"" Grid.Column=""2"" Content=""+ Gruppe"" Style=""{StaticResource DarkButton}"" Padding=""10,4""/>
                </Grid>
                <TextBox x:Name=""TxtSubGroups"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,8""/>

                <TextBlock Tag=""i18n:t1_sub_titles_lbl"" Text=""Zusätzliche Ziel-Reward-Titel (optional, kommagetrennt)"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,2""/>
                <Grid Margin=""0,0,0,4"">
                  <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""8""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
                  <ComboBox x:Name=""CmbPickSubTitle"" Grid.Column=""0"" Style=""{StaticResource DarkComboBox}""/>
                  <Button x:Name=""BtnAddSubTitle"" Tag=""i18n:t1_btn_add_reward"" Grid.Column=""2"" Content=""+ Reward"" Style=""{StaticResource DarkButton}"" Padding=""10,4""/>
                </Grid>
                <TextBox x:Name=""TxtSubTitles"" Style=""{StaticResource DarkTextBox}"" Margin=""0,0,0,8""/>

                <TextBlock Tag=""i18n:t1_sub_parent_lbl"" Text=""Übergeordnetes Menü"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,2""/>
                <ComboBox x:Name=""CmbSubParent"" Style=""{StaticResource DarkComboBox}"" Margin=""0,0,0,10""/>

                <StackPanel Orientation=""Horizontal"" Margin=""0,0,0,12"">
                  <CheckBox x:Name=""ChkSubBack"" Tag=""i18n:t1_chk_sub_back"" Content=""„Zurück“-Button anzeigen"" Margin=""0,0,18,0""/>
                  <CheckBox x:Name=""ChkSubKeepMain"" Tag=""i18n:t1_chk_sub_keepmain"" Content=""Hauptmenü zusätzlich sichtbar lassen""/>
                </StackPanel>

                <Button x:Name=""BtnApplySub"" Tag=""i18n:t1_btn_apply_sub"" Content=""✅ Submenü-Änderungen übernehmen"" Style=""{StaticResource GreenButton}"" HorizontalAlignment=""Left""/>
              </StackPanel>
            </ScrollViewer>

            <Border DockPanel.Dock=""Bottom"" Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""10,8"" Margin=""0,8,0,0"">
              <TextBlock Tag=""i18n:t1_dropdown_hint"" Text=""💡 Alle Dropdowns werden automatisch mit deinen echten Streamer.bot-Gruppen &amp; Rewards befüllt — kein Copy &amp; Paste nötig!"" Style=""{StaticResource HintStyle}""/>
            </Border>
          </DockPanel>
        </Border>
      </Grid>
        <!-- TAB 1 SUBMENÜ 1: ERWEITERT (LIVE-VARIABLEN-EDITOR) -->
        <Grid x:Name=""Tab1SubPanel1"" Grid.Row=""2"" Visibility=""Collapsed"">
          <Grid.RowDefinitions>
            <RowDefinition Height=""Auto""/>
            <RowDefinition Height=""10""/>
            <RowDefinition Height=""*""/>
          </Grid.RowDefinitions>

          <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""12,8"">
            <Grid>
              <Grid.ColumnDefinitions>
                <ColumnDefinition Width=""185""/>
                <ColumnDefinition Width=""8""/>
                <ColumnDefinition Width=""*""/>
                <ColumnDefinition Width=""8""/>
                <ColumnDefinition Width=""Auto""/>
              </Grid.ColumnDefinitions>
              <ComboBox x:Name=""CmbVarCat"" Grid.Column=""0"" Style=""{StaticResource DarkComboBox}""/>
              <TextBox x:Name=""TxtVarSearch"" Tag=""i18n:|tip:var_search_tip"" Grid.Column=""2"" Style=""{StaticResource DarkTextBox}"" ToolTip=""Nach Variablenname oder Beschreibung filtern""/>
              <Button x:Name=""BtnVarReload"" Tag=""i18n:var_btn_reload"" Grid.Column=""4"" Content=""🔄 Live laden"" Style=""{StaticResource PrimaryButton}"" Padding=""12,5""/>
            </Grid>
          </Border>

          <Grid Grid.Row=""2"">
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width=""*""/>
              <ColumnDefinition Width=""14""/>
              <ColumnDefinition Width=""380""/>
            </Grid.ColumnDefinitions>

            <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"" Padding=""12,10"">
              <DockPanel LastChildFill=""True"">
                <TextBlock DockPanel.Dock=""Top"" Tag=""i18n:var_list_title"" Text=""📋 STREAMER.BOT GLOBAL VARIABLES (LIVE)"" Style=""{StaticResource CardTitleStyle}""/>
                <ListBox x:Name=""ListPluginVars"" Background=""#16161D"" BorderBrush=""#323242"" Foreground=""#ECECF4"" FontFamily=""Consolas"" FontSize=""12""/>
              </DockPanel>
            </Border>

            <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"" Padding=""12,10"">
              <DockPanel LastChildFill=""False"">
                <StackPanel DockPanel.Dock=""Top"">
                  <TextBlock Tag=""i18n:var_edit_title"" Text=""✏️ WERT KORRIGIEREN / LIVE SETZEN"" Style=""{StaticResource CardTitleStyle}""/>
                  <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,10""/>

                  <TextBlock x:Name=""TxtVarSelKey"" Text=""—"" FontFamily=""Consolas"" FontSize=""13.5"" FontWeight=""Bold"" Foreground=""#C49BFF""/>
                  <TextBlock x:Name=""TxtVarSelDesc"" Tag=""i18n:var_select_hint"" Text=""Wähle links eine Variable aus."" Style=""{StaticResource HintStyle}"" Margin=""0,2,0,10""/>

                  <!-- INT / LONG EDITOR -->
                  <StackPanel x:Name=""PnlVarEditInt"" Visibility=""Collapsed"" Margin=""0,0,0,10"">
                    <TextBlock Tag=""i18n:var_int_lbl"" Text=""Ganzzahl-Wert:"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,4""/>
                    <TextBox x:Name=""TxtVarIntVal"" Style=""{StaticResource DarkTextBox}"" FontFamily=""Consolas"" FontSize=""13""/>
                    <WrapPanel Margin=""0,6,0,0"">
                      <Button x:Name=""BtnVarMinus10"" Content=""-10"" Style=""{StaticResource DarkButton}"" Padding=""8,3"" Margin=""0,0,5,0""/>
                      <Button x:Name=""BtnVarMinus1"" Content=""-1"" Style=""{StaticResource DarkButton}"" Padding=""8,3"" Margin=""0,0,5,0""/>
                      <Button x:Name=""BtnVarPlus1"" Content=""+1"" Style=""{StaticResource DarkButton}"" Padding=""8,3"" Margin=""0,0,5,0""/>
                      <Button x:Name=""BtnVarPlus10"" Content=""+10"" Style=""{StaticResource DarkButton}"" Padding=""8,3"" Margin=""0,0,5,0""/>
                      <Button x:Name=""BtnVarZero"" Content=""= 0"" Style=""{StaticResource DarkButton}"" Padding=""8,3""/>
                    </WrapPanel>
                  </StackPanel>

                  <!-- BOOL EDITOR -->
                  <StackPanel x:Name=""PnlVarEditBool"" Visibility=""Collapsed"" Margin=""0,0,0,10"">
                    <TextBlock Tag=""i18n:var_bool_lbl"" Text=""Status (Boolean):"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,6""/>
                    <Grid>
                      <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""8""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
                      <Button x:Name=""BtnVarBoolTrue"" Grid.Column=""0"" Content=""🟢 true"" Style=""{StaticResource GreenButton}"" Padding=""8,6""/>
                      <Button x:Name=""BtnVarBoolFalse"" Grid.Column=""2"" Content=""🔴 false"" Style=""{StaticResource DangerButton}"" Padding=""8,6""/>
                    </Grid>
                  </StackPanel>

                  <!-- STRING EDITOR -->
                  <StackPanel x:Name=""PnlVarEditStr"" Visibility=""Visible"" Margin=""0,0,0,10"">
                    <TextBlock Tag=""i18n:var_str_lbl"" Text=""Text-Wert:"" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,4""/>
                    <TextBox x:Name=""TxtVarStrVal"" Style=""{StaticResource DarkTextBox}"" FontFamily=""Consolas"" AcceptsReturn=""True"" TextWrapping=""Wrap"" Height=""66"" VerticalContentAlignment=""Top""/>
                  </StackPanel>

                  <Grid Margin=""0,2,0,0"">
                    <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""6""/><ColumnDefinition Width=""Auto""/><ColumnDefinition Width=""6""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
                    <Button x:Name=""BtnVarApply"" Tag=""i18n:var_btn_apply"" Grid.Column=""0"" Content=""✅ Live setzen"" Style=""{StaticResource GreenButton}"" Padding=""10,6""/>
                    <Button x:Name=""BtnVarReset"" Tag=""i18n:var_btn_reset"" Grid.Column=""2"" Content=""↺ Standard"" Style=""{StaticResource DarkButton}"" Padding=""10,6""/>
                    <Button x:Name=""BtnVarUnset"" Tag=""i18n:|tip:var_unset_tip"" Grid.Column=""4"" Content=""🗑️"" Style=""{StaticResource DangerButton}"" Padding=""10,6"" ToolTip=""Variable in Streamer.bot löschen (Unset)""/>
                  </Grid>
                </StackPanel>

                <!-- FREIE VARIABLE -->
                <Border DockPanel.Dock=""Bottom"" Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""10,8"">
                  <StackPanel>
                    <TextBlock Tag=""i18n:var_custom_title"" Text=""➕ Freie Global-Variable setzen"" FontWeight=""Bold"" FontSize=""11.5"" Foreground=""#C4C4DC"" Margin=""0,0,0,6""/>
                    <Grid Margin=""0,0,0,6"">
                      <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""6""/><ColumnDefinition Width=""82""/></Grid.ColumnDefinitions>
                      <TextBox x:Name=""TxtCustomVarKey"" Grid.Column=""0"" Style=""{StaticResource DarkTextBox}"" FontFamily=""Consolas"" ToolTip=""Variablenname (z. B. sbot_rewardmenu_custom)""/>
                      <ComboBox x:Name=""CmbCustomVarType"" Grid.Column=""2"" Style=""{StaticResource DarkComboBox}""/>
                    </Grid>
                    <Grid>
                      <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""6""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
                      <TextBox x:Name=""TxtCustomVarVal"" Grid.Column=""0"" Style=""{StaticResource DarkTextBox}"" FontFamily=""Consolas""/>
                      <Button x:Name=""BtnCustomVarApply"" Tag=""i18n:var_custom_apply"" Grid.Column=""2"" Content=""Setzen"" Style=""{StaticResource PrimaryButton}"" Padding=""10,4""/>
                    </Grid>
                  </StackPanel>
                </Border>
              </DockPanel>
            </Border>
          </Grid>
        </Grid>
      </Grid>

      <!-- TAB 2: INTERAKTIVER MENÜ-SIMULATOR (MIT ECHTEN STREAMER.BOT REWARDS) -->
      <Grid x:Name=""TabPanel1"" Visibility=""Collapsed"">
        <Grid.RowDefinitions>
          <RowDefinition Height=""Auto""/>
          <RowDefinition Height=""12""/>
          <RowDefinition Height=""*""/>
        </Grid.RowDefinitions>

        <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""12,10"">
          <DockPanel>
            <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"">
              <RadioButton x:Name=""RbSimDry"" Tag=""i18n:t2_rb_dry"" GroupName=""SimMode"" Content=""🧪 Trockenlauf (sicher)"" IsChecked=""True"" Margin=""0,0,12,0""/>
              <RadioButton x:Name=""RbSimLive"" Tag=""i18n:t2_rb_live"" GroupName=""SimMode"" Content=""⚡ Live auf Twitch schalten"" Foreground=""#FBBF24"" Margin=""0,0,14,0""/>
              <Button x:Name=""BtnSimLoad"" Tag=""i18n:t2_btn_load"" Content=""🔄 Echte Rewards aus Streamer.bot laden"" Style=""{StaticResource PrimaryButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
              <Button x:Name=""BtnSimReset"" Tag=""i18n:t2_btn_main"" Content=""🏠 Hauptmenü"" Style=""{StaticResource DarkButton}"" Padding=""10,5""/>
            </StackPanel>
            <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
              <TextBlock Tag=""i18n:t2_cur_menu_lbl"" Text=""📍 Aktuelles Menü:"" Foreground=""#9A9AB0"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
              <TextBlock x:Name=""TxtSimBreadcrumb"" Text=""🏠 Hauptmenü"" Foreground=""#C49BFF"" FontWeight=""Bold"" FontSize=""14"" VerticalAlignment=""Center""/>
            </StackPanel>
          </DockPanel>
        </Border>

        <Grid Grid.Row=""2"">
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width=""*""/>
            <ColumnDefinition Width=""16""/>
            <ColumnDefinition Width=""380""/>
          </Grid.ColumnDefinitions>

          <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"">
            <DockPanel LastChildFill=""True"">
              <DockPanel DockPanel.Dock=""Top"" Margin=""0,0,0,6"">
                <TextBlock Tag=""i18n:t2_preview_title"" Text=""🎮 TWITCH-KANALPUNKTE VORSCHAU (KLICKBAR &amp; SORTIERBAR!)"" Style=""{StaticResource CardTitleStyle}"" Margin=""0"" VerticalAlignment=""Center""/>
                <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"">
                  <TextBlock x:Name=""TxtSimCount"" Text=""0 Rewards geladen"" Style=""{StaticResource HintStyle}"" VerticalAlignment=""Center"" Margin=""0,0,10,0""/>
                  <Button x:Name=""BtnSimApplyOrder"" Tag=""i18n:t2_btn_apply_order"" Content=""⚡ Reihenfolge auf Twitch"" Style=""{StaticResource GreenButton}"" Padding=""8,3"" Margin=""0,0,6,0"" ToolTip=""Deaktiviert und aktiviert Rewards gleicher Kosten in exakt dieser Reihenfolge live auf Twitch""/>
                  <Button x:Name=""BtnSimResetOrder"" Tag=""i18n:t2_btn_reset_order"" Content=""↺ Sortierung"" Style=""{StaticResource DarkButton}"" Padding=""8,3""/>
                </StackPanel>
              </DockPanel>
              <DockPanel DockPanel.Dock=""Top"" Margin=""0,0,0,8"">
                <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
                  <TextBlock Tag=""i18n:t2_prefix_lbl"" Text=""🏷️ Sortier-Präfix:"" Foreground=""#9A9AB0"" FontSize=""11.5"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                  <ComboBox x:Name=""CmbSimPrefixMode"" Width=""195"" Style=""{StaticResource DarkComboBox}"" Margin=""0,0,8,0"" ToolTip=""Wähle zwischen sichtbarer Nummerierung (01_Reward) oder unsichtbarem Zero-Width-Präfix""/>
                </StackPanel>
                <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"">
                  <Button x:Name=""BtnSimRenameOrder"" Tag=""i18n:t2_btn_rename"" Content=""🏷️ Umbenennen (ID bleibt)"" Style=""{StaticResource PrimaryButton}"" Padding=""9,3"" Margin=""0,0,6,0"" ToolTip=""Benennt alle eigenen Rewards dieses Menüs per Twitch-API in exakter GUI-Reihenfolge um — die Reward-ID bleibt zu 100 % unverändert""/>
                  <Button x:Name=""BtnSimStripPrefixes"" Tag=""i18n:t2_btn_strip"" Content=""🧹 Präfixe entfernen"" Style=""{StaticResource DarkButton}"" Padding=""8,3"" ToolTip=""Entfernt sichtbare (01_) und unsichtbare Sortier-Präfixe aller eigenen Rewards dieses Menüs (ID bleibt unverändert)""/>
                </StackPanel>
              </DockPanel>
              <Border DockPanel.Dock=""Top"" Height=""1"" Background=""#30303E"" Margin=""0,0,0,10""/>
              <ScrollViewer VerticalScrollBarVisibility=""Auto"">
                <WrapPanel x:Name=""PnlSimTiles""/>
              </ScrollViewer>
            </DockPanel>
          </Border>

          <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
            <DockPanel LastChildFill=""True"">
              <DockPanel DockPanel.Dock=""Top"" Margin=""0,0,0,8"">
                <TextBlock Tag=""i18n:t2_log_title"" Text=""📋 SIMULATIONS-PROTOKOLL &amp; GRUPPEN"" Style=""{StaticResource CardTitleStyle}"" Margin=""0"" VerticalAlignment=""Center""/>
                <Button x:Name=""BtnSimShowAll"" Tag=""i18n:t2_btn_show_all"" DockPanel.Dock=""Right"" Content=""📊 Alle Gruppen"" Style=""{StaticResource DarkButton}"" Padding=""8,3"" HorizontalAlignment=""Right""/>
              </DockPanel>
              <Border DockPanel.Dock=""Top"" Height=""1"" Background=""#30303E"" Margin=""0,0,0,10""/>
              <ScrollViewer VerticalScrollBarVisibility=""Auto"">
                <TextBlock x:Name=""TxtSimLog"" Text=""Klicke oben auf „Echte Rewards aus Streamer.bot laden“, um deine Kanalpunkte-Rewards zu importieren und interaktiv durch die Menüs zu navigieren."" Foreground=""#DCDCEB"" FontFamily=""Consolas"" FontSize=""11.5"" TextWrapping=""Wrap"" LineHeight=""18""/>
              </ScrollViewer>
            </DockPanel>
          </Border>
        </Grid>
      </Grid>

      <!-- TAB 3: SPRACHE & TEXTE -->
      <Grid x:Name=""TabPanel2"" Visibility=""Collapsed"">
        <Grid.RowDefinitions><RowDefinition Height=""Auto""/><RowDefinition Height=""12""/><RowDefinition Height=""*""/></Grid.RowDefinitions>
        <Border Grid.Row=""0"" Style=""{StaticResource CardStyle}"" Padding=""14,10"">
          <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
            <TextBlock Tag=""i18n:lang_lbl"" Text=""🌐 Aktive Sprache:"" VerticalAlignment=""Center"" FontWeight=""SemiBold"" Margin=""0,0,10,0""/>
            <ComboBox x:Name=""CmbLang"" Width=""170"" Style=""{StaticResource DarkComboBox}""/>
            <Button x:Name=""BtnLoadTemplate"" Tag=""i18n:lang_btn_tpl"" Content=""📋 Vorlage in Custom übernehmen"" Style=""{StaticResource DarkButton}"" Margin=""12,0,8,0""/>
            <Button x:Name=""BtnResetTexts"" Tag=""i18n:lang_btn_reset"" Content=""↺ Zurücksetzen"" Style=""{StaticResource DarkButton}""/>
          </StackPanel>
        </Border>
        <Grid Grid.Row=""2"">
          <Grid.ColumnDefinitions><ColumnDefinition Width=""280""/><ColumnDefinition Width=""14""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
          <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"" Padding=""10"">
            <DockPanel><TextBlock DockPanel.Dock=""Top"" Tag=""i18n:lang_keys_title"" Text=""📝 NACHRICHTEN (12)"" Style=""{StaticResource CardTitleStyle}""/><ListBox x:Name=""ListMsgs"" Background=""#17171E"" Foreground=""#E8E8F4"" BorderBrush=""#323242"" BorderThickness=""1""/></DockPanel>
          </Border>
          <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
            <DockPanel LastChildFill=""False"">
              <StackPanel DockPanel.Dock=""Top"">
                <TextBlock x:Name=""LblEditKey"" Tag=""i18n:lang_editor_title"" Text=""Text bearbeiten:"" Style=""{StaticResource CardTitleStyle}""/>
                <TextBox x:Name=""TxtMsgEditor"" Style=""{StaticResource DarkTextBox}"" AcceptsReturn=""True"" TextWrapping=""Wrap"" Height=""90"" VerticalContentAlignment=""Top"" Margin=""0,0,0,10""/>
                <WrapPanel x:Name=""PnlTokens"" Margin=""0,0,0,12""/>
              </StackPanel>
              <Border DockPanel.Dock=""Bottom"" Background=""#17171E"" BorderBrush=""#3E3E54"" BorderThickness=""1"" CornerRadius=""6"" Padding=""12,10"">
                <StackPanel>
                  <TextBlock Tag=""i18n:lang_preview_title"" Text=""💬 LIVE-CHAT-VORSCHAU"" Foreground=""#A970FF"" FontSize=""11"" FontWeight=""Bold"" Margin=""0,0,0,4""/>
                  <TextBlock x:Name=""TxtChatPreview"" Foreground=""#F0F0F8"" FontSize=""12.5"" TextWrapping=""Wrap""/>
                </StackPanel>
              </Border>
            </DockPanel>
          </Border>
        </Grid>
      </Grid>

      <!-- TAB 4: UPDATE & KANAL -->
      <Grid x:Name=""TabPanel3"" Visibility=""Collapsed"">
        <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""16""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
        <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"">
          <StackPanel>
            <TextBlock Tag=""i18n:upd_chan_title"" Text=""📡 UPDATE-KANAL &amp; PRIVATES REPO"" Style=""{StaticResource CardTitleStyle}""/>
            <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,12""/>
            <Border x:Name=""BdChanStable"" Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1.5"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,10"">
              <StackPanel><RadioButton x:Name=""RbChanStable"" Tag=""i18n:upd_stable_radio"" GroupName=""UpdateChan"" Content=""📦 Stable (GitHub-Releases)"" FontWeight=""SemiBold""/><TextBlock Tag=""i18n:upd_stable_hint"" Text=""Stabile Releases von main."" Style=""{StaticResource HintStyle}"" Margin=""24,4,0,0""/></StackPanel>
            </Border>
            <Border x:Name=""BdChanDev"" Background=""#17171E"" BorderBrush=""#9146FF"" BorderThickness=""1.5"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,14"">
              <StackPanel><RadioButton x:Name=""RbChanDev"" Tag=""i18n:upd_dev_radio"" GroupName=""UpdateChan"" Content=""🧪 Dev / Beta (dev-Branch)"" FontWeight=""SemiBold""/><TextBlock Tag=""i18n:upd_dev_hint"" Text=""Neueste Builds direkt vom dev-Branch."" Style=""{StaticResource HintStyle}"" Margin=""24,4,0,0""/></StackPanel>
            </Border>
            <CheckBox x:Name=""ChkAutoUpd"" Tag=""i18n:upd_auto_chk"" Content=""Automatisch auf Updates prüfen (alle 24h)"" Margin=""0,0,0,10""/>
            <CheckBox x:Name=""ChkNotifyChat"" Tag=""i18n:upd_notify_chk"" Content=""Bei neuem Update im Twitch-Chat benachrichtigen"" Margin=""0,0,0,14""/>

            <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,12""/>
            <TextBlock Tag=""i18n:upd_tok_title"" Text=""🔑 GITHUB-TOKEN (OPTIONAL, DPAPI-VERSCHLÜSSELT)"" Style=""{StaticResource CardTitleStyle}""/>
            <TextBlock x:Name=""TxtTokenStatus"" Text=""Status: wird geprüft..."" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,6""/>
            <PasswordBox x:Name=""PwdGitHubToken"" Background=""#17171E"" Foreground=""#F0F0F8"" BorderBrush=""#3A3A4C"" BorderThickness=""1"" Padding=""8,5"" CaretBrush=""#F0F0F8"" Margin=""0,0,0,8""/>
            <Grid>
              <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""8""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
              <Button x:Name=""BtnSaveToken"" Tag=""i18n:upd_tok_save"" Grid.Column=""0"" Content=""🔒 Token verschlüsselt speichern"" Style=""{StaticResource DarkButton}""/>
              <Button x:Name=""BtnClearToken"" Tag=""i18n:upd_tok_clear"" Grid.Column=""2"" Content=""🗑️ Entfernen"" Style=""{StaticResource DangerButton}""/>
            </Grid>
          </StackPanel>
        </Border>
        <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
          <DockPanel LastChildFill=""False"">
            <StackPanel DockPanel.Dock=""Top"">
              <TextBlock Tag=""i18n:upd_ctrl_title"" Text=""🚀 UPDATE-STEUERUNG"" Style=""{StaticResource CardTitleStyle}""/>
              <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,12""/>
              <Border x:Name=""BdUpdBanner"" Background=""#2E2414"" BorderBrush=""#F59E0B"" BorderThickness=""1.5"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,12"">
                <StackPanel>
                  <TextBlock Tag=""i18n:upd_installed_lbl"" Text=""Installierte Version:"" Style=""{StaticResource HintStyle}""/>
                  <TextBlock x:Name=""TxtUpdBannerVer"" Text=""v1.0.0-dev (DEV)"" FontSize=""15"" FontWeight=""Bold"" Foreground=""#FCD34D"" Margin=""0,2,0,2""/>
                  <TextBlock x:Name=""TxtUpdBannerRemote"" Text=""Remote-Version: wird geprüft..."" Foreground=""#FCD34D"" FontSize=""12"" Margin=""0,0,0,2""/>
                  <TextBlock x:Name=""TxtUpdResult"" Text=""Automatischer Abgleich mit GitHub läuft..."" Foreground=""#FDE68A"" FontSize=""12"" TextWrapping=""Wrap""/>
                </StackPanel>
              </Border>
              <Button x:Name=""BtnCheckUpd"" Tag=""i18n:upd_btn_check"" Content=""🔍 Jetzt auf Updates prüfen"" Style=""{StaticResource DarkButton}"" Margin=""0,0,0,8""/>
              <Button x:Name=""BtnDlUpd"" Tag=""i18n:upd_btn_dl"" Content=""⬇️ Update herunterladen (update.sb)"" Style=""{StaticResource PrimaryButton}"" Margin=""0,0,0,8""/>
              <Button x:Name=""BtnRollback"" Tag=""i18n:upd_btn_rb"" Content=""⏪ Rollback auf letztes Stable-Release"" Style=""{StaticResource AmberButton}"" Margin=""0,0,0,8""/>
              <Button x:Name=""BtnOpenUpdDir"" Tag=""i18n:upd_btn_open"" Content=""📂 Update-Ordner öffnen"" Style=""{StaticResource DarkButton}""/>
            </StackPanel>
            <TextBlock DockPanel.Dock=""Bottom"" Text=""Ablage: plugins\sbot_rewardmenu\updates\&lt;ver|dev-sha&gt;\update.sb"" Style=""{StaticResource HintStyle}""/>
          </DockPanel>
        </Border>
      </Grid>

      <!-- TAB 5: SYSTEM & STATUS -->
      <Grid x:Name=""TabPanel4"" Visibility=""Collapsed"">
        <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""16""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
        <Border Grid.Column=""0"" Style=""{StaticResource CardStyle}"">
          <DockPanel LastChildFill=""False"">
            <StackPanel DockPanel.Dock=""Top"">
              <DockPanel Margin=""0,0,0,8"">
                <TextBlock Tag=""i18n:sys_live_title"" Text=""📡 LIVE-STATUS &amp; NOTFALL-STEUERUNG"" Foreground=""#D7C2FF"" FontWeight=""Bold"" FontSize=""12.5"" VerticalAlignment=""Center""/>
                <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"">
                  <Ellipse x:Name=""EllLiveDot"" Width=""8"" Height=""8"" Fill=""#22C55E"" Margin=""0,0,6,0""/>
                  <TextBlock x:Name=""TxtLiveBadge"" Text=""HAUPTMENÜ"" Foreground=""#4ADE80"" FontSize=""11.5"" FontWeight=""Bold""/>
                </StackPanel>
              </DockPanel>
              <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,12""/>
              <Border Background=""#17171E"" BorderBrush=""#3E3E54"" BorderThickness=""1"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,12"">
                <TextBlock x:Name=""TxtLiveBox"" Foreground=""#E8E8F4"" FontSize=""12.5"" TextWrapping=""Wrap"" LineHeight=""20""/>
              </Border>
              <Border Background=""#17171E"" BorderBrush=""#323242"" BorderThickness=""1"" CornerRadius=""6"" Padding=""10,8"" Margin=""0,0,0,12"">
                <TextBlock Text=""📌 Einrichtung in Streamer.bot (1 Trigger reicht!):&#10;Die Action '[Reward Menu] - Auto-Router (All Rewards)' lauscht auf Twitch → Channel Reward Redemption und schaltet automatisch bei jedem konfigurierten Eintritts-Reward oder 'Zurück' das Menü um."" Style=""{StaticResource HintStyle}"" LineHeight=""17""/>
              </Border>
              <Button x:Name=""BtnForceMain"" Tag=""i18n:sys_btn_force_main"" Content=""🏠 Live auf Hauptmenü zurücksetzen"" Style=""{StaticResource AmberButton}"" Margin=""0,0,0,9""/>
            </StackPanel>
            <TextBlock DockPanel.Dock=""Bottom"" Tag=""i18n:sys_save_hint"" Text=""Hinweis: Änderungen werden nach Klick auf „Speichern“ sofort von allen laufenden Actions übernommen."" Style=""{StaticResource HintStyle}""/>
          </DockPanel>
        </Border>
        <Border Grid.Column=""2"" Style=""{StaticResource CardStyle}"">
          <DockPanel LastChildFill=""False"">
            <StackPanel DockPanel.Dock=""Top"">
              <TextBlock Tag=""i18n:sys_diag_title"" Text=""🛠️ DIAGNOSE, DEBUG &amp; ABLAGE"" Style=""{StaticResource CardTitleStyle}""/>
              <Border Height=""1"" Background=""#30303E"" Margin=""0,0,0,12""/>
              <CheckBox x:Name=""ChkDebug"" Tag=""i18n:sys_debug_chk"" Content=""Erweitertes Debug-Logging im Streamer.bot-Log aktivieren"" Margin=""0,0,0,14""/>
              <Border Background=""#17171E"" BorderBrush=""#3E3E54"" BorderThickness=""1"" CornerRadius=""6"" Padding=""12,10"" Margin=""0,0,0,14"">
                <TextBlock Text=""💾 Einheitliche Plugin-Ablagestruktur:&#10;• settings.json: plugins\sbot_rewardmenu\data\settings.json&#10;• Auto-Backups: plugins\sbot_rewardmenu\data\backups\ (letzte 10)&#10;• GitHub Token: plugins\sbot_rewardmenu\data\github_token.txt&#10;• Updates: plugins\sbot_rewardmenu\updates\&lt;ver|dev-sha&gt;\"" Style=""{StaticResource HintStyle}"" LineHeight=""18""/>
              </Border>
            </StackPanel>
            <StackPanel DockPanel.Dock=""Bottom"">
              <Grid Margin=""0,0,0,8"">
                <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""10""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
                <Button x:Name=""BtnOpenPluginDir"" Tag=""i18n:sys_btn_plugin_dir"" Grid.Column=""0"" Content=""📂 Plugin-Ordner"" Style=""{StaticResource DarkButton}""/>
                <Button x:Name=""BtnOpenDataDir"" Tag=""i18n:sys_btn_data_dir"" Grid.Column=""2"" Content=""📁 Data-Ordner"" Style=""{StaticResource DarkButton}""/>
              </Grid>
              <Grid>
                <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""10""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
                <Button x:Name=""BtnOpenBackupsDir"" Tag=""i18n:sys_btn_backups_dir"" Grid.Column=""0"" Content=""🗂️ Backups-Ordner"" Style=""{StaticResource DarkButton}""/>
                <Button x:Name=""BtnMigrate"" Tag=""i18n:sys_btn_migrate"" Grid.Column=""2"" Content=""📋 Legacy-Migration"" Style=""{StaticResource AmberButton}""/>
              </Grid>
            </StackPanel>
          </DockPanel>
        </Border>
      </Grid>

      <!-- TAB 6: CHANGELOG -->
      <Grid x:Name=""TabPanel5"" Visibility=""Collapsed"">
        <Border Style=""{StaticResource CardStyle}"">
          <DockPanel LastChildFill=""True"">
            <DockPanel DockPanel.Dock=""Top"" Margin=""0,0,0,8"">
              <TextBlock Tag=""i18n:chg_title"" Text=""📜 LETZTE FIXES &amp; ÄNDERUNGEN (GITHUB)"" Foreground=""#D7C2FF"" FontWeight=""Bold"" FontSize=""12.5"" VerticalAlignment=""Center""/>
              <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"">
                <Button x:Name=""BtnLogDev"" Tag=""i18n:chg_btn_dev"" Content=""🧪 Dev-Commits"" Style=""{StaticResource DarkButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
                <Button x:Name=""BtnLogStable"" Tag=""i18n:chg_btn_stable"" Content=""📦 Releases"" Style=""{StaticResource DarkButton}"" Padding=""10,5"" Margin=""0,0,10,0""/>
                <Button x:Name=""BtnLogRefresh"" Tag=""i18n:chg_btn_refresh"" Content=""🔄 Aktualisieren"" Style=""{StaticResource DarkButton}"" Padding=""10,5"" Margin=""0,0,6,0""/>
                <Button x:Name=""BtnLogOpenGitHub"" Tag=""i18n:chg_btn_github"" Content=""🌐 Auf GitHub öffnen"" Style=""{StaticResource DarkButton}"" Padding=""10,5""/>
              </StackPanel>
            </DockPanel>
            <Border DockPanel.Dock=""Top"" Height=""1"" Background=""#30303E"" Margin=""0,0,0,10""/>
            <TextBlock x:Name=""TxtChangelogMeta"" Tag=""i18n:chg_meta_init"" DockPanel.Dock=""Top"" Text=""Klicke auf „Aktualisieren“ oder wechsle die Ansicht, um die letzten Fixes aus GitHub zu laden."" Style=""{StaticResource HintStyle}"" Margin=""0,0,0,10""/>
            <ScrollViewer VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"">
              <StackPanel x:Name=""PnlChangelogList"" Margin=""0,0,4,0""/>
            </ScrollViewer>
          </DockPanel>
        </Border>
      </Grid>
    </Grid>
  </DockPanel>
</Window>";
    }

    private Window BuildSettingsWindow()
    {
        Window win = (Window)XamlReader.Parse(BuildSettingsXaml());
        RewardMenuSettings working = GetLoadedSettings().Clone();
        working.Language = NormalizeLanguage(working.Language);
        string currentUiLang = ResolveGuiLanguage(working.Language);
        Action<string> applyGuiLanguage = null;

        win.Title = $"{UiText("hdr_title", currentUiLang)} — v{ScriptVersion} ({working.UpdateChannel.ToUpperInvariant()})";
        ImageSource icon = CreateRewardMenuWindowIcon();
        if (icon != null) win.Icon = icon;
        win.SourceInitialized += delegate { ApplyDarkTitleBar(new WindowInteropHelper(win).Handle); };

        Func<byte, byte, byte, SolidColorBrush> brush = delegate (byte r, byte g, byte b) { return new SolidColorBrush(Color.FromRgb(r, g, b)); };

        var txtVerBadge = (TextBlock)win.FindName("TxtVerBadge");
        var bdChanBadge = (Border)win.FindName("BdChanBadge");
        var txtChanBadge = (TextBlock)win.FindName("TxtChanBadge");
        var txtStatus = (TextBlock)win.FindName("TxtStatus");
        var btnDefaults = (Button)win.FindName("BtnDefaults");
        var btnCancel = (Button)win.FindName("BtnCancel");
        var btnSave = (Button)win.FindName("BtnSave");

        var navBtns = new Button[]
        {
            (Button)win.FindName("NavBtn0"), (Button)win.FindName("NavBtn1"), (Button)win.FindName("NavBtn2"),
            (Button)win.FindName("NavBtn3"), (Button)win.FindName("NavBtn4"), (Button)win.FindName("NavBtn5")
        };
        var tabPanels = new UIElement[]
        {
            (UIElement)win.FindName("TabPanel0"), (UIElement)win.FindName("TabPanel1"), (UIElement)win.FindName("TabPanel2"),
            (UIElement)win.FindName("TabPanel3"), (UIElement)win.FindName("TabPanel4"), (UIElement)win.FindName("TabPanel5")
        };

        Action onSimulatorTabSelected = null;
        Action onChangelogTabSelected = null;
        Action<int> selectTab = delegate (int idx)
        {
            for (int i = 0; i < tabPanels.Length; i++)
            {
                bool active = (i == idx);
                tabPanels[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                navBtns[i].Foreground = active ? brush(255, 255, 255) : brush(154, 154, 176);
                navBtns[i].Background = active ? brush(34, 29, 49) : Brushes.Transparent;
                navBtns[i].BorderBrush = active ? brush(145, 70, 255) : Brushes.Transparent;
                navBtns[i].FontWeight = active ? FontWeights.Bold : FontWeights.Medium;
            }
            if (idx == 1 && onSimulatorTabSelected != null) onSimulatorTabSelected();
            if (idx == 5 && onChangelogTabSelected != null) onChangelogTabSelected();
        };
        for (int i = 0; i < navBtns.Length; i++)
        {
            int t = i;
            navBtns[i].Click += delegate { selectTab(t); };
        }
        selectTab(0);

        // Tab 1 Sub-Navigation (Allgemein / Erweitert - Live-Variablen-Editor)
        var tab1SubBtns = new Button[]
        {
            (Button)win.FindName("Tab1SubBtn0"),
            (Button)win.FindName("Tab1SubBtn1")
        };
        var tab1SubPanels = new UIElement[]
        {
            (UIElement)win.FindName("Tab1SubPanel0"),
            (UIElement)win.FindName("Tab1SubPanel1")
        };
        ConvertContainerToMasonry(tab1SubPanels[0] as FrameworkElement, 340.0, 3, 14.0);

        var cmbVarCat = (ComboBox)win.FindName("CmbVarCat");
        var txtVarSearch = (TextBox)win.FindName("TxtVarSearch");
        var btnVarReload = (Button)win.FindName("BtnVarReload");
        var listPluginVars = (ListBox)win.FindName("ListPluginVars");
        var txtVarSelKey = (TextBlock)win.FindName("TxtVarSelKey");
        var txtVarSelDesc = (TextBlock)win.FindName("TxtVarSelDesc");
        var pnlVarEditInt = (StackPanel)win.FindName("PnlVarEditInt");
        var txtVarIntVal = (TextBox)win.FindName("TxtVarIntVal");
        var btnVarMinus10 = (Button)win.FindName("BtnVarMinus10");
        var btnVarMinus1 = (Button)win.FindName("BtnVarMinus1");
        var btnVarPlus1 = (Button)win.FindName("BtnVarPlus1");
        var btnVarPlus10 = (Button)win.FindName("BtnVarPlus10");
        var btnVarZero = (Button)win.FindName("BtnVarZero");
        var pnlVarEditBool = (StackPanel)win.FindName("PnlVarEditBool");
        var btnVarBoolTrue = (Button)win.FindName("BtnVarBoolTrue");
        var btnVarBoolFalse = (Button)win.FindName("BtnVarBoolFalse");
        var pnlVarEditStr = (StackPanel)win.FindName("PnlVarEditStr");
        var txtVarStrVal = (TextBox)win.FindName("TxtVarStrVal");
        var btnVarApply = (Button)win.FindName("BtnVarApply");
        var btnVarReset = (Button)win.FindName("BtnVarReset");
        var btnVarUnset = (Button)win.FindName("BtnVarUnset");
        var txtCustomVarKey = (TextBox)win.FindName("TxtCustomVarKey");
        var cmbCustomVarType = (ComboBox)win.FindName("CmbCustomVarType");
        var txtCustomVarVal = (TextBox)win.FindName("TxtCustomVarVal");
        var btnCustomVarApply = (Button)win.FindName("BtnCustomVarApply");

        cmbCustomVarType.Items.Add("string");
        cmbCustomVarType.Items.Add("int");
        cmbCustomVarType.Items.Add("long");
        cmbCustomVarType.Items.Add("bool");
        cmbCustomVarType.SelectedIndex = 0;

        PluginVarDescriptor[] allPluginVars = GetKnownPluginVariables();
        List<PluginVarDescriptor> filteredPluginVars = new List<PluginVarDescriptor>();
        bool pluginVarBoolDraft = false;
        bool suppressPluginVarCatChange = false;

        Func<byte, byte, byte, SolidColorBrush> tab1Brush = delegate (byte r, byte g, byte b)
        {
            return new SolidColorBrush(Color.FromRgb(r, g, b));
        };

        Action rebuildPluginVarCategories = delegate
        {
            suppressPluginVarCatChange = true;
            string allCatsLbl = UiText("var_all_cats", currentUiLang);
            string prevCat = cmbVarCat.SelectedItem != null ? cmbVarCat.SelectedItem.ToString() : allCatsLbl;
            cmbVarCat.Items.Clear();
            cmbVarCat.Items.Add(allCatsLbl);
            var seenCats = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < allPluginVars.Length; i++)
            {
                string c = allPluginVars[i].Category;
                if (!string.IsNullOrEmpty(c) && !seenCats.ContainsKey(c)) { seenCats[c] = true; cmbVarCat.Items.Add(c); }
            }
            int catIdx = 0;
            for (int i = 0; i < cmbVarCat.Items.Count; i++)
            {
                if (string.Equals(cmbVarCat.Items[i].ToString(), prevCat, StringComparison.OrdinalIgnoreCase))
                {
                    catIdx = i;
                    break;
                }
            }
            cmbVarCat.SelectedIndex = catIdx;
            suppressPluginVarCatChange = false;
        };
        rebuildPluginVarCategories();

        Action<bool> updatePluginVarBoolDraftUi = delegate (bool val)
        {
            pluginVarBoolDraft = val;
            btnVarBoolTrue.Opacity = val ? 1.0 : 0.45;
            btnVarBoolFalse.Opacity = val ? 0.45 : 1.0;
        };

        Action loadSelectedPluginVarIntoEditor = delegate
        {
            int idx = listPluginVars.SelectedIndex;
            if (idx < 0 || idx >= filteredPluginVars.Count) return;
            PluginVarDescriptor d = filteredPluginVars[idx];
            string curVal = ReadLivePluginVariable(d.Key, d.Type, d.Persisted);
            string persistTag = d.Persisted ? "" : "  [TEMP]";
            txtVarSelKey.Text = d.Key + "  [" + d.Type.ToUpperInvariant() + "]" + persistTag;
            txtVarSelDesc.Text = d.Description;
            bool isNum = d.Type == "int" || d.Type == "long";
            pnlVarEditInt.Visibility = isNum ? Visibility.Visible : Visibility.Collapsed;
            pnlVarEditBool.Visibility = d.Type == "bool" ? Visibility.Visible : Visibility.Collapsed;
            pnlVarEditStr.Visibility = (!isNum && d.Type != "bool") ? Visibility.Visible : Visibility.Collapsed;
            if (isNum) txtVarIntVal.Text = string.IsNullOrEmpty(curVal) ? "0" : curVal;
            else if (d.Type == "bool") updatePluginVarBoolDraftUi(string.Equals(curVal, "true", StringComparison.OrdinalIgnoreCase));
            else txtVarStrVal.Text = curVal;
        };

        Action<bool> refreshPluginVarsList = delegate (bool reloadDescriptors)
        {
            if (reloadDescriptors)
            {
                allPluginVars = GetKnownPluginVariables();
                rebuildPluginVarCategories();
            }
            string prevKey = (listPluginVars.SelectedIndex >= 0 && listPluginVars.SelectedIndex < filteredPluginVars.Count)
                ? filteredPluginVars[listPluginVars.SelectedIndex].Key : null;
            string allCatsLbl = UiText("var_all_cats", currentUiLang);
            string cat = cmbVarCat.SelectedItem != null ? cmbVarCat.SelectedItem.ToString() : allCatsLbl;
            string q = (txtVarSearch.Text ?? "").Trim().ToLowerInvariant();
            filteredPluginVars.Clear();
            listPluginVars.Items.Clear();
            int selIdx = -1;
            for (int i = 0; i < allPluginVars.Length; i++)
            {
                PluginVarDescriptor d = allPluginVars[i];
                if (cat != allCatsLbl && !string.Equals(d.Category, cat, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(q) &&
                    d.Key.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0 &&
                    d.Description.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0) continue;
                filteredPluginVars.Add(d);
                string liveVal = ReadLivePluginVariable(d.Key, d.Type, d.Persisted);
                string shortVal = liveVal.Length > 28 ? (liveVal.Substring(0, 25) + "...") : liveVal;
                string tag = d.Type == "int" ? "[INT] " : (d.Type == "long" ? "[LONG]" : (d.Type == "bool" ? "[BOOL]" : "[STR] "));
                string tempTag = d.Persisted ? "" : "[TEMP] ";
                listPluginVars.Items.Add(tag + " " + tempTag + d.Key + "  =  " + (string.IsNullOrEmpty(shortVal) ? "\"\"" : shortVal));
                if (prevKey != null && string.Equals(prevKey, d.Key, StringComparison.OrdinalIgnoreCase))
                    selIdx = filteredPluginVars.Count - 1;
            }
            if (selIdx >= 0) listPluginVars.SelectedIndex = selIdx;
            else if (listPluginVars.Items.Count > 0) listPluginVars.SelectedIndex = 0;
            loadSelectedPluginVarIntoEditor();
        };

        Action<int> selectTab1Sub = delegate (int idx)
        {
            for (int i = 0; i < tab1SubPanels.Length; i++)
            {
                bool active = (i == idx);
                tab1SubPanels[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                tab1SubBtns[i].Background = active ? tab1Brush(46, 34, 72) : tab1Brush(42, 42, 56);
                tab1SubBtns[i].BorderBrush = active ? tab1Brush(145, 70, 255) : tab1Brush(66, 66, 86);
                tab1SubBtns[i].Foreground = active ? tab1Brush(215, 194, 255) : tab1Brush(220, 220, 235);
            }
            if (idx == 1) refreshPluginVarsList(true);
        };
        tab1SubBtns[0].Click += delegate { selectTab1Sub(0); };
        tab1SubBtns[1].Click += delegate { selectTab1Sub(1); };
        selectTab1Sub(0);

        cmbVarCat.SelectionChanged += delegate { if (!suppressPluginVarCatChange) refreshPluginVarsList(false); };
        txtVarSearch.TextChanged += delegate { refreshPluginVarsList(false); };
        btnVarReload.Click += delegate { refreshPluginVarsList(true); txtStatus.Text = UiText("var_status_reloaded", currentUiLang); };
        listPluginVars.SelectionChanged += delegate { loadSelectedPluginVarIntoEditor(); };

        Action<long> stepPluginVarNum = delegate (long delta)
        {
            long cur;
            long.TryParse((txtVarIntVal.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out cur);
            txtVarIntVal.Text = (cur + delta).ToString(CultureInfo.InvariantCulture);
        };
        btnVarMinus10.Click += delegate { stepPluginVarNum(-10); };
        btnVarMinus1.Click += delegate { stepPluginVarNum(-1); };
        btnVarPlus1.Click += delegate { stepPluginVarNum(1); };
        btnVarPlus10.Click += delegate { stepPluginVarNum(10); };
        btnVarZero.Click += delegate { txtVarIntVal.Text = "0"; };
        btnVarBoolTrue.Click += delegate { updatePluginVarBoolDraftUi(true); };
        btnVarBoolFalse.Click += delegate { updatePluginVarBoolDraftUi(false); };

        btnVarApply.Click += delegate
        {
            int idx = listPluginVars.SelectedIndex;
            if (idx < 0 || idx >= filteredPluginVars.Count) return;
            PluginVarDescriptor d = filteredPluginVars[idx];
            bool isNum = d.Type == "int" || d.Type == "long";
            string raw = isNum ? txtVarIntVal.Text : (d.Type == "bool" ? (pluginVarBoolDraft ? "true" : "false") : txtVarStrVal.Text);
            string err;
            if (WriteLivePluginVariable(d.Key, d.Type, raw, d.Persisted, out err))
            {
                refreshPluginVarsList(false);
                txtStatus.Text = UiTextFmt("var_status_applied", currentUiLang, d.Key, raw);
            }
            else
            {
                txtStatus.Text = "⚠️ Fehler: " + err;
            }
        };
        btnVarReset.Click += delegate
        {
            int idx = listPluginVars.SelectedIndex;
            if (idx < 0 || idx >= filteredPluginVars.Count) return;
            PluginVarDescriptor d = filteredPluginVars[idx];
            string err;
            if (WriteLivePluginVariable(d.Key, d.Type, d.DefaultValue, d.Persisted, out err))
            {
                refreshPluginVarsList(false);
                txtStatus.Text = "↺ Auf Standard zurückgesetzt: " + d.Key + " = " + d.DefaultValue;
            }
        };
        btnVarUnset.Click += delegate
        {
            int idx = listPluginVars.SelectedIndex;
            if (idx < 0 || idx >= filteredPluginVars.Count) return;
            PluginVarDescriptor d = filteredPluginVars[idx];
            try
            {
                CPH.UnsetGlobalVar(d.Key, d.Persisted);
                refreshPluginVarsList(false);
                txtStatus.Text = "🗑️ Variable gelöscht (Unset): " + d.Key;
            }
            catch (Exception ex) { txtStatus.Text = "⚠️ Unset fehlgeschlagen: " + SanitizeLogText(ex.Message); }
        };
        btnCustomVarApply.Click += delegate
        {
            string k = (txtCustomVarKey.Text ?? "").Trim();
            string t = cmbCustomVarType.SelectedItem != null ? cmbCustomVarType.SelectedItem.ToString() : "string";
            string v = txtCustomVarVal.Text ?? "";
            string err;
            if (WriteLivePluginVariable(k, t, v, true, out err))
            {
                refreshPluginVarsList(true);
                txtStatus.Text = "✅ Freie Variable live gesetzt: " + k + " (" + t + ") = " + v;
            }
            else
            {
                txtStatus.Text = "⚠️ " + err;
            }
        };

        Action<string> applyChanBadge = delegate (string ch)
        {
            bool isDev = string.Equals(ch, "dev", StringComparison.OrdinalIgnoreCase);
            txtVerBadge.Text = "v" + ScriptVersion;
            txtChanBadge.Text = UiText(isDev ? "hdr_chan_dev" : "hdr_chan_stable", currentUiLang);
            txtChanBadge.Foreground = isDev ? brush(251, 191, 36) : brush(74, 222, 128);
            bdChanBadge.Background = isDev ? brush(58, 43, 18) : brush(20, 50, 34);
            bdChanBadge.BorderBrush = isDev ? brush(180, 116, 9) : brush(34, 197, 94);
        };
        applyChanBadge(working.UpdateChannel);
        txtStatus.Text = UiTextFmt("status_ready", currentUiLang, FormatChatSafePath(GetSettingsFilePath(), false));

        // Tab 1 controls
        var chkEnabled = (CheckBox)win.FindName("ChkEnabled");
        var txtMainGroups = (TextBox)win.FindName("TxtMainGroups");
        var txtMainTitles = (TextBox)win.FindName("TxtMainTitles");
        var txtBackTitle = (TextBox)win.FindName("TxtBackTitle");
        var chkOnlyOwned = (CheckBox)win.FindName("ChkOnlyOwned");
        var chkOnlyKnown = (CheckBox)win.FindName("ChkOnlyKnown");
        var chkNotifySwitch = (CheckBox)win.FindName("ChkNotifySwitch");
        var chkAutoRefund = (CheckBox)win.FindName("ChkAutoRefund");
        var txtEnableDelayMs = (TextBox)win.FindName("TxtEnableDelayMs");
        var btnAddSub = (Button)win.FindName("BtnAddSub");
        var btnDelSub = (Button)win.FindName("BtnDelSub");
        var listSubmenus = (ListBox)win.FindName("ListSubmenus");

        var txtSubId = (TextBox)win.FindName("TxtSubId");
        var txtSubName = (TextBox)win.FindName("TxtSubName");
        var txtSubEntry = (TextBox)win.FindName("TxtSubEntry");
        var txtSubGroups = (TextBox)win.FindName("TxtSubGroups");
        var txtSubTitles = (TextBox)win.FindName("TxtSubTitles");
        var cmbSubParent = (ComboBox)win.FindName("CmbSubParent");
        var chkSubBack = (CheckBox)win.FindName("ChkSubBack");
        var btnRefreshRewards = (Button)win.FindName("BtnRefreshRewards");
        var cmbPickMainGroup = (ComboBox)win.FindName("CmbPickMainGroup");
        var btnAddMainGroup = (Button)win.FindName("BtnAddMainGroup");
        var cmbPickBackReward = (ComboBox)win.FindName("CmbPickBackReward");
        var btnSetBackReward = (Button)win.FindName("BtnSetBackReward");
        var cmbPickSubEntry = (ComboBox)win.FindName("CmbPickSubEntry");
        var btnSetSubEntry = (Button)win.FindName("BtnSetSubEntry");
        var cmbPickSubGroup = (ComboBox)win.FindName("CmbPickSubGroup");
        var btnAddSubGroup = (Button)win.FindName("BtnAddSubGroup");
        var cmbPickSubTitle = (ComboBox)win.FindName("CmbPickSubTitle");
        var btnAddSubTitle = (Button)win.FindName("BtnAddSubTitle");
        var chkSubKeepMain = (CheckBox)win.FindName("ChkSubKeepMain");
        var btnApplySub = (Button)win.FindName("BtnApplySub");

        // Tab 2 Simulator controls
        var rbSimDry = (RadioButton)win.FindName("RbSimDry");
        var rbSimLive = (RadioButton)win.FindName("RbSimLive");
        var btnSimLoad = (Button)win.FindName("BtnSimLoad");
        var btnSimReset = (Button)win.FindName("BtnSimReset");
        var btnSimApplyOrder = (Button)win.FindName("BtnSimApplyOrder");
        var btnSimResetOrder = (Button)win.FindName("BtnSimResetOrder");
        var cmbSimPrefixMode = (ComboBox)win.FindName("CmbSimPrefixMode");
        var btnSimRenameOrder = (Button)win.FindName("BtnSimRenameOrder");
        var btnSimStripPrefixes = (Button)win.FindName("BtnSimStripPrefixes");
        var txtSimBreadcrumb = (TextBlock)win.FindName("TxtSimBreadcrumb");
        var txtSimCount = (TextBlock)win.FindName("TxtSimCount");
        var pnlSimTiles = (WrapPanel)win.FindName("PnlSimTiles");
        var btnSimShowAll = (Button)win.FindName("BtnSimShowAll");
        var txtSimLog = (TextBlock)win.FindName("TxtSimLog");

        cmbSimPrefixMode.Items.Add("01_ Sichtbar (Standard)");
        cmbSimPrefixMode.Items.Add("Unsichtbar (Zero-Width)");
        cmbSimPrefixMode.SelectedIndex = 0;

        // Tab 3 controls
        var cmbLang = (ComboBox)win.FindName("CmbLang");
        var btnLoadTemplate = (Button)win.FindName("BtnLoadTemplate");
        var btnResetTexts = (Button)win.FindName("BtnResetTexts");
        var listMsgs = (ListBox)win.FindName("ListMsgs");
        var lblEditKey = (TextBlock)win.FindName("LblEditKey");
        var txtMsgEditor = (TextBox)win.FindName("TxtMsgEditor");
        var pnlTokens = (WrapPanel)win.FindName("PnlTokens");
        var txtChatPreview = (TextBlock)win.FindName("TxtChatPreview");

        string[] langs = new string[] { "de", "en", "es", "fr", "pt-br", "tr", "nl", "pl", "custom" };
        for (int i = 0; i < langs.Length; i++) cmbLang.Items.Add(langs[i]);
        for (int i = 0; i < MessageKeys.Length; i++) listMsgs.Items.Add(MessageKeys[i]);

        string[] tokens = new string[] { "%menu%", "%user%", "%currentVersion%", "%latestVersion%", "%filePath%", "%url%" };
        for (int i = 0; i < tokens.Length; i++)
        {
            string tok = tokens[i];
            var chip = new Button
            {
                Content = tok,
                Background = brush(46, 34, 72),
                Foreground = brush(215, 194, 255),
                BorderBrush = brush(107, 63, 160),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 5, 5),
                FontSize = 11.5,
                FontFamily = new FontFamily("Consolas")
            };
            chip.Click += delegate
            {
                int pos = txtMsgEditor.CaretIndex;
                string cur = txtMsgEditor.Text ?? "";
                txtMsgEditor.Text = cur.Insert(pos, tok);
                txtMsgEditor.CaretIndex = pos + tok.Length;
                txtMsgEditor.Focus();
            };
            pnlTokens.Children.Add(chip);
        }

        // Tab 4 controls
        var bdChanStable = (Border)win.FindName("BdChanStable");
        var bdChanDev = (Border)win.FindName("BdChanDev");
        var rbChanStable = (RadioButton)win.FindName("RbChanStable");
        var rbChanDev = (RadioButton)win.FindName("RbChanDev");
        var chkAutoUpd = (CheckBox)win.FindName("ChkAutoUpd");
        var chkNotifyChat = (CheckBox)win.FindName("ChkNotifyChat");
        var bdUpdBanner = (Border)win.FindName("BdUpdBanner");
        var txtUpdBannerVer = (TextBlock)win.FindName("TxtUpdBannerVer");
        var txtUpdBannerRemote = (TextBlock)win.FindName("TxtUpdBannerRemote");
        var txtUpdResult = (TextBlock)win.FindName("TxtUpdResult");
        var btnCheckUpd = (Button)win.FindName("BtnCheckUpd");
        var btnDlUpd = (Button)win.FindName("BtnDlUpd");
        var btnRollback = (Button)win.FindName("BtnRollback");
        var btnOpenUpdDir = (Button)win.FindName("BtnOpenUpdDir");
        var txtTokenStatus = (TextBlock)win.FindName("TxtTokenStatus");
        var pwdGitHubToken = (PasswordBox)win.FindName("PwdGitHubToken");
        var btnSaveToken = (Button)win.FindName("BtnSaveToken");
        var btnClearToken = (Button)win.FindName("BtnClearToken");

        // Tab 5 controls
        var chkDebug = (CheckBox)win.FindName("ChkDebug");
        var btnOpenPluginDir = (Button)win.FindName("BtnOpenPluginDir");
        var btnOpenDataDir = (Button)win.FindName("BtnOpenDataDir");
        var btnOpenBackupsDir = (Button)win.FindName("BtnOpenBackupsDir");
        var btnMigrate = (Button)win.FindName("BtnMigrate");
        var ellLiveDot = (System.Windows.Shapes.Ellipse)win.FindName("EllLiveDot");
        var txtLiveBadge = (TextBlock)win.FindName("TxtLiveBadge");
        var txtLiveBox = (TextBlock)win.FindName("TxtLiveBox");
        var btnForceMain = (Button)win.FindName("BtnForceMain");

        // Tab 6 controls
        var btnLogDev = (Button)win.FindName("BtnLogDev");
        var btnLogStable = (Button)win.FindName("BtnLogStable");
        var btnLogRefresh = (Button)win.FindName("BtnLogRefresh");
        var btnLogOpenGitHub = (Button)win.FindName("BtnLogOpenGitHub");
        var txtChangelogMeta = (TextBlock)win.FindName("TxtChangelogMeta");
        var pnlChangelogList = (StackPanel)win.FindName("PnlChangelogList");

        bool isWindowClosed = false;
        bool isBindingUi = false;
        win.Closed += delegate { isWindowClosed = true; };

        // Tab 1 Submenu list management
        Action refreshSubmenuList = delegate
        {
            int prev = listSubmenus.SelectedIndex;
            listSubmenus.Items.Clear();
            for (int i = 0; i < working.Submenus.Count; i++)
            {
                RewardSubmenuConfig m = working.Submenus[i];
                listSubmenus.Items.Add(m.DisplayName + "  (" + m.Id + ")");
            }
            if (listSubmenus.Items.Count > 0)
                listSubmenus.SelectedIndex = (prev >= 0 && prev < listSubmenus.Items.Count) ? prev : 0;
        };

        Action loadSelectedSubmenu = delegate
        {
            int idx = listSubmenus.SelectedIndex;
            if (idx < 0 || idx >= working.Submenus.Count) return;
            RewardSubmenuConfig m = working.Submenus[idx];
            txtSubId.Text = m.Id ?? "";
            txtSubName.Text = m.DisplayName ?? "";
            txtSubEntry.Text = m.EntryRewardTitle ?? "";
            txtSubGroups.Text = m.TargetGroups ?? "";
            txtSubTitles.Text = m.TargetTitles ?? "";
            cmbSubParent.Items.Clear();
            cmbSubParent.Items.Add("(Hauptmenü)");
            for (int pi = 0; pi < working.Submenus.Count; pi++)
            {
                if (working.Submenus[pi] != null && !string.Equals(working.Submenus[pi].Id, m.Id, StringComparison.OrdinalIgnoreCase))
                    cmbSubParent.Items.Add(working.Submenus[pi].Id);
            }
            cmbSubParent.SelectedItem = string.IsNullOrEmpty(m.ParentMenuId) ? "(Hauptmenü)" : m.ParentMenuId;
            if (cmbSubParent.SelectedIndex < 0) cmbSubParent.SelectedIndex = 0;
            chkSubBack.IsChecked = m.ShowBackButton;
            chkSubKeepMain.IsChecked = m.KeepMainVisible;
        };
        listSubmenus.SelectionChanged += delegate { loadSelectedSubmenu(); };

        btnAddSub.Click += delegate
        {
            var newSub = new RewardSubmenuConfig
            {
                Id = "sub_" + (working.Submenus.Count + 1),
                DisplayName = "Neues Submenü " + (working.Submenus.Count + 1),
                EntryRewardTitle = "",
                TargetGroups = "",
                ShowBackButton = true
            };
            working.Submenus.Add(newSub);
            refreshSubmenuList();
            listSubmenus.SelectedIndex = working.Submenus.Count - 1;
            txtStatus.Text = "Neues Submenü hinzugefügt — bitte ausfüllen & übernehmen.";
        };

        btnDelSub.Click += delegate
        {
            int idx = listSubmenus.SelectedIndex;
            if (idx < 0 || idx >= working.Submenus.Count) return;
            working.Submenus.RemoveAt(idx);
            refreshSubmenuList();
            txtStatus.Text = "Submenü entfernt.";
        };

        btnApplySub.Click += delegate
        {
            int idx = listSubmenus.SelectedIndex;
            if (idx < 0 || idx >= working.Submenus.Count) return;
            RewardSubmenuConfig m = working.Submenus[idx];
            m.Id = string.IsNullOrWhiteSpace(txtSubId.Text) ? ("sub_" + (idx + 1)) : txtSubId.Text.Trim();
            m.DisplayName = string.IsNullOrWhiteSpace(txtSubName.Text) ? m.Id : txtSubName.Text.Trim();
            m.EntryRewardTitle = (txtSubEntry.Text ?? "").Trim();
            m.TargetGroups = (txtSubGroups.Text ?? "").Trim();
            m.TargetTitles = (txtSubTitles.Text ?? "").Trim();
            string selParent = cmbSubParent.SelectedItem != null ? cmbSubParent.SelectedItem.ToString() : "(Hauptmenü)";
            m.ParentMenuId = selParent == "(Hauptmenü)" ? "" : selParent;
            m.ShowBackButton = chkSubBack.IsChecked == true;
            m.KeepMainVisible = chkSubKeepMain.IsChecked == true;
            refreshSubmenuList();
            txtStatus.Text = "Submenü '" + m.DisplayName + "' übernommen (zum Sichern auf 'Speichern' klicken).";
        };

        Action<TextBox, string> appendCsvValue = delegate (TextBox tb, string val)
        {
            if (string.IsNullOrWhiteSpace(val)) return;
            List<string> cur = SplitCsv(tb.Text);
            if (!ContainsIgnoreCase(cur, val.Trim()))
                cur.Add(val.Trim());
            tb.Text = string.Join(", ", cur.ToArray());
        };

        Action populateRewardDropdowns = delegate
        {
            List<RewardSnapshot> live = LoadLiveStreamerBotRewards(out string err);
            var groups = new List<string>();
            var titles = new List<string>();
            for (int i = 0; i < live.Count; i++)
            {
                if (!string.IsNullOrEmpty(live[i].Group) && !ContainsIgnoreCase(groups, live[i].Group))
                    groups.Add(live[i].Group);
                if (!string.IsNullOrEmpty(live[i].Title) && !ContainsIgnoreCase(titles, live[i].Title))
                    titles.Add(live[i].Title);
            }
            groups.Sort(StringComparer.OrdinalIgnoreCase);
            titles.Sort(StringComparer.OrdinalIgnoreCase);

            cmbPickMainGroup.Items.Clear();
            cmbPickSubGroup.Items.Clear();
            for (int i = 0; i < groups.Count; i++)
            {
                cmbPickMainGroup.Items.Add(groups[i]);
                cmbPickSubGroup.Items.Add(groups[i]);
            }
            if (groups.Count > 0)
            {
                cmbPickMainGroup.SelectedIndex = 0;
                cmbPickSubGroup.SelectedIndex = 0;
            }

            cmbPickBackReward.Items.Clear();
            cmbPickSubEntry.Items.Clear();
            cmbPickSubTitle.Items.Clear();
            for (int i = 0; i < titles.Count; i++)
            {
                cmbPickBackReward.Items.Add(titles[i]);
                cmbPickSubEntry.Items.Add(titles[i]);
                cmbPickSubTitle.Items.Add(titles[i]);
            }
            if (titles.Count > 0)
            {
                cmbPickBackReward.SelectedIndex = 0;
                cmbPickSubEntry.SelectedIndex = 0;
                cmbPickSubTitle.SelectedIndex = 0;
            }

            txtStatus.Text = string.IsNullOrEmpty(err)
                ? (live.Count + " Rewards & " + groups.Count + " Gruppen aus Streamer.bot geladen.")
                : ("Hinweis: " + err);
        };

        btnRefreshRewards.Click += delegate { populateRewardDropdowns(); };
        btnAddMainGroup.Click += delegate { if (cmbPickMainGroup.SelectedItem != null) appendCsvValue(txtMainGroups, cmbPickMainGroup.SelectedItem.ToString()); };
        btnSetBackReward.Click += delegate { if (cmbPickBackReward.SelectedItem != null) txtBackTitle.Text = cmbPickBackReward.SelectedItem.ToString(); };
        btnSetSubEntry.Click += delegate { if (cmbPickSubEntry.SelectedItem != null) txtSubEntry.Text = cmbPickSubEntry.SelectedItem.ToString(); };
        btnAddSubGroup.Click += delegate { if (cmbPickSubGroup.SelectedItem != null) appendCsvValue(txtSubGroups, cmbPickSubGroup.SelectedItem.ToString()); };
        btnAddSubTitle.Click += delegate { if (cmbPickSubTitle.SelectedItem != null) appendCsvValue(txtSubTitles, cmbPickSubTitle.SelectedItem.ToString()); };

        Action syncWorkingHeaderFields = delegate
        {
            working.Enabled = chkEnabled.IsChecked == true;
            working.MainGroups = (txtMainGroups.Text ?? "").Trim();
            working.MainTitles = (txtMainTitles.Text ?? "").Trim();
            working.BackButtonTitle = string.IsNullOrWhiteSpace(txtBackTitle.Text) ? "Zurück" : txtBackTitle.Text.Trim();
            working.OnlyManageOwnedRewards = chkOnlyOwned.IsChecked == true;
            working.OnlyManageKnownGroups = chkOnlyKnown.IsChecked == true;
            working.NotifyChatOnSwitch = chkNotifySwitch.IsChecked == true;
            working.AutoRefundNavigation = chkAutoRefund.IsChecked == true;
            int delayParsed;
            if (int.TryParse((txtEnableDelayMs.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out delayParsed))
                working.EnableDelayMs = Math.Max(0, Math.Min(2000, delayParsed));
            working.RenamePrefixMode = cmbSimPrefixMode.SelectedIndex == 1 ? "invisible" : "numeric";
        };

        // Tab 2: INTERACTIVE SIMULATOR (WITH PER-MENU REWARD SORTING)
        List<RewardSnapshot> simRewards = new List<RewardSnapshot>();
        string simCurrentMenuId = "";
        bool simLoadedOnce = false;
        bool simBusy = false;

        Action<MenuEvaluationResult, bool> drawSimulatorResult = null;
        Action<string> renderSimulator = null;

        Action<string, List<RewardSnapshot>, int, int> moveRewardInOrder = delegate (string menuId, List<RewardSnapshot> currentVisible, int fromIdx, int toIdx)
        {
            if (currentVisible == null || fromIdx < 0 || toIdx < 0 || fromIdx >= currentVisible.Count || toIdx >= currentVisible.Count) return;
            if (currentVisible[fromIdx].Cost != currentVisible[toIdx].Cost)
            {
                txtStatus.Text = "Hinweis: Twitch sortiert immer zuerst nach Preis — Verschieben ist nur innerhalb gleicher Kosten (" + currentVisible[fromIdx].Cost + " Pkt.) möglich.";
                return;
            }
            var newOrder = new List<string>(currentVisible.Count);
            for (int i = 0; i < currentVisible.Count; i++)
                newOrder.Add(StripOrderPrefix(currentVisible[i].Title ?? ""));
            string moved = newOrder[fromIdx];
            newOrder.RemoveAt(fromIdx);
            newOrder.Insert(toIdx, moved);

            RewardSubmenuConfig sub = FindSubmenuById(working, menuId);
            if (sub != null) sub.RewardOrder = newOrder;
            else working.MainRewardOrder = newOrder;

            txtStatus.Text = "Reihenfolge (" + currentVisible[fromIdx].Cost + " Pkt.) geändert: '" + moved + "' → #" + (toIdx + 1) + " ('⚡ Reihenfolge auf Twitch' oder 'Speichern' klicken).";
            // Redraw in dry-run preview without re-toggling Twitch immediately
            MenuEvaluationResult preview = EvaluateMenuState(working, menuId, simRewards);
            drawSimulatorResult(preview, false);
        };

        drawSimulatorResult = delegate (MenuEvaluationResult eval, bool liveMode)
        {
            simCurrentMenuId = eval.TargetMenuId;
            txtSimBreadcrumb.Text = eval.TargetMenuName;
            txtSimCount.Text = simRewards.Count + " Rewards  •  " + eval.VisibleRewards.Count + " sichtbar";

            pnlSimTiles.Children.Clear();

            if (eval.VisibleRewards.Count == 0)
            {
                pnlSimTiles.Children.Add(new TextBlock
                {
                    Text = simRewards.Count == 0
                        ? "Noch keine Rewards geladen — klicke oben auf „Echte Rewards aus Streamer.bot laden“."
                        : "Keine Rewards passen zu den Gruppen/Titeln dieses Menüs! Klicke rechts auf „📊 Alle Gruppen“, um deine echten Streamer.bot-Gruppennamen zu sehen.",
                    Foreground = brush(154, 154, 176),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(6, 12, 6, 12)
                });
            }

            List<RewardSnapshot> visibleSnapshot = new List<RewardSnapshot>(eval.VisibleRewards);
            for (int i = 0; i < eval.VisibleRewards.Count; i++)
            {
                RewardSnapshot r = eval.VisibleRewards[i];
                bool isBack = !string.IsNullOrEmpty(working.BackButtonTitle) &&
                    RewardTitlesMatch(r.Title, working.BackButtonTitle);

                RewardSubmenuConfig opensSub = null;
                for (int sIdx = 0; sIdx < working.Submenus.Count; sIdx++)
                {
                    if (working.Submenus[sIdx] != null && !string.IsNullOrEmpty(working.Submenus[sIdx].EntryRewardTitle) &&
                        RewardTitlesMatch(r.Title, working.Submenus[sIdx].EntryRewardTitle))
                    {
                        opensSub = working.Submenus[sIdx];
                        break;
                    }
                }

                SolidColorBrush tileBg = isBack ? brush(58, 43, 18) : (opensSub != null ? brush(46, 34, 72) : brush(23, 23, 30));
                SolidColorBrush tileBd = isBack ? brush(180, 116, 9) : (opensSub != null ? brush(145, 70, 255) : brush(58, 58, 76));

                int idxCaptured = i;
                bool canMoveLeft = (i > 0 && eval.VisibleRewards[i - 1].Cost == r.Cost);
                bool canMoveRight = (i < eval.VisibleRewards.Count - 1 && eval.VisibleRewards[i + 1].Cost == r.Cost);
                var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var movePanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                DockPanel.SetDock(movePanel, Dock.Right);

                var btnLeft = new Button
                {
                    Content = "◀",
                    Width = 22,
                    Height = 20,
                    Padding = new Thickness(0),
                    Margin = new Thickness(0, 0, 3, 0),
                    FontSize = 10,
                    Background = brush(38, 38, 52),
                    Foreground = brush(220, 220, 238),
                    BorderBrush = brush(66, 66, 86),
                    BorderThickness = new Thickness(1),
                    IsEnabled = canMoveLeft,
                    ToolTip = canMoveLeft
                        ? "Nach links / früher aktivieren (gleiche Kosten: " + r.Cost + " Pkt.)"
                        : "Twitch sortiert immer zuerst nach Preis — Verschieben nur innerhalb gleicher Kosten (" + r.Cost + " Pkt.) möglich"
                };
                btnLeft.Click += delegate (object sObj, RoutedEventArgs eArgs)
                {
                    eArgs.Handled = true;
                    moveRewardInOrder(eval.TargetMenuId, visibleSnapshot, idxCaptured, idxCaptured - 1);
                };

                var btnRight = new Button
                {
                    Content = "▶",
                    Width = 22,
                    Height = 20,
                    Padding = new Thickness(0),
                    FontSize = 10,
                    Background = brush(38, 38, 52),
                    Foreground = brush(220, 220, 238),
                    BorderBrush = brush(66, 66, 86),
                    BorderThickness = new Thickness(1),
                    IsEnabled = canMoveRight,
                    ToolTip = canMoveRight
                        ? "Nach rechts / später aktivieren (gleiche Kosten: " + r.Cost + " Pkt.)"
                        : "Twitch sortiert immer zuerst nach Preis — Verschieben nur innerhalb gleicher Kosten (" + r.Cost + " Pkt.) möglich"
                };
                btnRight.Click += delegate (object sObj, RoutedEventArgs eArgs)
                {
                    eArgs.Handled = true;
                    moveRewardInOrder(eval.TargetMenuId, visibleSnapshot, idxCaptured, idxCaptured + 1);
                };

                movePanel.Children.Add(btnLeft);
                movePanel.Children.Add(btnRight);
                topRow.Children.Add(movePanel);
                topRow.Children.Add(new TextBlock
                {
                    Text = "#" + (i + 1),
                    Foreground = brush(145, 195, 255),
                    FontFamily = new FontFamily("Consolas"),
                    FontWeight = FontWeights.Bold,
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var tileContent = new StackPanel();
                tileContent.Children.Add(topRow);
                tileContent.Children.Add(new TextBlock
                {
                    Text = r.Title,
                    Foreground = brush(245, 245, 255),
                    FontWeight = FontWeights.Bold,
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap
                });
                tileContent.Children.Add(new TextBlock
                {
                    Text = (string.IsNullOrEmpty(r.Group) ? "(ohne Gruppe)" : r.Group)
                        + "  •  " + r.Cost + " Pkt."
                        + (InvisibleOrderPrefixRegex.IsMatch(r.Title ?? "") ? "  •  [ZW]" : "")
                        + (r.IsOurs ? "" : "  ⚠️ extern"),
                    Foreground = brush(165, 165, 190),
                    FontSize = 11,
                    Margin = new Thickness(0, 3, 0, 0)
                });
                if (isBack)
                {
                    tileContent.Children.Add(new TextBlock { Text = "↩ Klick → Zurück", Foreground = brush(251, 191, 36), FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 0) });
                }
                else if (opensSub != null)
                {
                    tileContent.Children.Add(new TextBlock { Text = "📂 Klick → Öffnet " + opensSub.DisplayName, Foreground = brush(196, 155, 255), FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 0) });
                }

                var tileBtn = new Button
                {
                    Content = tileContent,
                    Background = tileBg,
                    BorderBrush = tileBd,
                    BorderThickness = new Thickness(1.5),
                    Padding = new Thickness(10, 8, 10, 9),
                    Margin = new Thickness(0, 0, 10, 10),
                    Width = 200,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };

                RewardSubmenuConfig targetSubCaptured = opensSub;
                bool isBackCaptured = isBack;
                string titleCaptured = r.Title;
                tileBtn.Click += delegate
                {
                    if (isBackCaptured)
                    {
                        RewardSubmenuConfig cur = FindSubmenuById(working, simCurrentMenuId);
                        string parentId = cur != null ? (cur.ParentMenuId ?? "") : "";
                        renderSimulator(parentId);
                    }
                    else if (targetSubCaptured != null)
                    {
                        renderSimulator(targetSubCaptured.Id);
                    }
                    else
                    {
                        txtStatus.Text = "Aktion-Reward '" + titleCaptured + "' ausgelöst (bleibt im aktuellen Menü).";
                    }
                };
                pnlSimTiles.Children.Add(tileBtn);
            }

            // Build simulation diff log with numbered activation order
            var logSb = new StringBuilder();
            logSb.AppendLine(liveMode ? "⚡ MODUS: LIVE (sequenziell auf Twitch geschaltet!)" : "🧪 MODUS: TROCKENLAUF (keine Änderung auf Twitch)");
            logSb.AppendLine("Ziel-Menü: " + eval.TargetMenuName);
            logSb.AppendLine("Aktivierungs-Pause: " + working.EnableDelayMs + " ms pro Reward");
            logSb.AppendLine("Sichtbar: " + eval.VisibleRewards.Count + " | +EIN: " + eval.ToEnable.Count + " | -AUS: " + eval.ToDisable.Count);
            logSb.AppendLine();
            if (eval.ToEnable.Count > 0)
            {
                logSb.AppendLine("🟢 AKTIVIERUNGS-REIHENFOLGE (Preis ↑ → Wunschreihenfolge):");
                for (int i = 0; i < eval.ToEnable.Count; i++)
                    logSb.AppendLine("  " + (i + 1) + ". + " + eval.ToEnable[i].Title + " [" + eval.ToEnable[i].Group + "] (" + eval.ToEnable[i].Cost + " Pkt.)");
                logSb.AppendLine();
            }
            if (eval.ToDisable.Count > 0)
            {
                logSb.AppendLine("🔴 WÜRDEN DEAKTIVIERT:");
                for (int i = 0; i < eval.ToDisable.Count; i++)
                    logSb.AppendLine("  - " + eval.ToDisable[i].Title + " [" + eval.ToDisable[i].Group + "] (" + eval.ToDisable[i].Cost + " Pkt.)");
                logSb.AppendLine();
            }
            if (eval.Warnings.Count > 0)
            {
                logSb.AppendLine("⚠️ HINWEISE:");
                for (int i = 0; i < eval.Warnings.Count; i++)
                    logSb.AppendLine("  ! " + eval.Warnings[i]);
                logSb.AppendLine();
            }

            // Preview planned ID-preserving renames for the current menu
            List<RewardRenamePlanItem> renamePreview = BuildMenuRenamePlan(working, eval.TargetMenuId, simRewards, stripOnly: false, out _);
            var previewChanges = new List<RewardRenamePlanItem>();
            for (int i = 0; i < renamePreview.Count; i++)
            {
                if (string.IsNullOrEmpty(renamePreview[i].SkippedReason))
                    previewChanges.Add(renamePreview[i]);
            }
            string modeLabel = string.Equals(working.RenamePrefixMode, "invisible", StringComparison.OrdinalIgnoreCase)
                ? "Unsichtbar (Zero-Width)"
                : "Sichtbar (01_)";
            logSb.AppendLine("🏷️ UMBENENNUNGS-VORSCHAU [" + modeLabel + "] (ID bleibt unverändert):");
            if (previewChanges.Count == 0)
            {
                logSb.AppendLine("  ✓ Alle eigenen Rewards entsprechen bereits diesem Präfix-Modus.");
            }
            else
            {
                for (int i = 0; i < previewChanges.Count; i++)
                {
                    RewardRenamePlanItem it = previewChanges[i];
                    string truncNote = it.WasTruncated ? " [45-Zeichen-Limit]" : "";
                    logSb.AppendLine("  • " + FormatTitleForLog(it.OldTitle) + " → " + FormatTitleForLog(it.NewTitle) + truncNote);
                }
            }
            txtSimLog.Text = logSb.ToString().TrimEnd();
        };

        Action<string, bool> runLiveSimulatorApply = delegate (string menuId, bool forceReorder)
        {
            if (simBusy) return;
            syncWorkingHeaderFields();
            simBusy = true;
            txtStatus.Text = "⚡ Schalte Rewards sequenziell auf Twitch (" + working.EnableDelayMs + " ms Pause)...";
            RewardMenuSettings snap = working.Clone();
            ThreadPool.QueueUserWorkItem(delegate
            {
                MenuEvaluationResult eval;
                ApplyMenuTransition(snap, menuId, dryRun: false, out eval, forceReorder: forceReorder);
                List<RewardSnapshot> refreshed = LoadLiveStreamerBotRewards(out string _);
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    simBusy = false;
                    if (isWindowClosed) return;
                    simRewards = refreshed;
                    drawSimulatorResult(eval, true);
                    txtStatus.Text = "⚡ Menü '" + eval.TargetMenuName + "' in Wunschreihenfolge auf Twitch aktiviert.";
                }));
            });
        };

        renderSimulator = delegate (string menuId)
        {
            if (simBusy) return;
            syncWorkingHeaderFields();
            bool liveMode = rbSimLive.IsChecked == true;

            if (liveMode)
            {
                runLiveSimulatorApply(menuId, true);
            }
            else
            {
                MenuEvaluationResult eval = EvaluateMenuState(working, menuId, simRewards);
                drawSimulatorResult(eval, false);
            }
        };

        Action reloadLiveRewardsForSim = delegate
        {
            simRewards = LoadLiveStreamerBotRewards(out string err);
            simLoadedOnce = true;
            if (!string.IsNullOrEmpty(err))
                txtSimLog.Text = "❌ Fehler beim Laden aus Streamer.bot:\n" + err;
            renderSimulator(simCurrentMenuId);
            txtStatus.Text = simRewards.Count + " Twitch-Rewards aus Streamer.bot geladen.";
        };

        onSimulatorTabSelected = delegate
        {
            if (!simLoadedOnce) reloadLiveRewardsForSim();
            else renderSimulator(simCurrentMenuId);
        };
        Action<bool> runRewardRenameBatch = delegate (bool stripOnly)
        {
            if (simBusy) return;
            syncWorkingHeaderFields();
            if (simRewards.Count == 0)
            {
                simRewards = LoadLiveStreamerBotRewards(out string _);
                simLoadedOnce = true;
            }

            List<RewardRenamePlanItem> plan = BuildMenuRenamePlan(working, simCurrentMenuId, simRewards, stripOnly, out MenuEvaluationResult eval);
            var pending = new List<RewardRenamePlanItem>();
            for (int i = 0; i < plan.Count; i++)
            {
                if (string.IsNullOrEmpty(plan[i].SkippedReason))
                    pending.Add(plan[i]);
            }

            if (pending.Count == 0)
            {
                txtStatus.Text = stripOnly
                    ? "Keine Sortier-Präfixe bei eigenen Rewards dieses Menüs gefunden."
                    : "Alle eigenen Rewards dieses Menüs haben bereits den passenden sortierten Titel.";
                return;
            }

            var confirmSb = new StringBuilder();
            confirmSb.AppendLine(stripOnly
                ? ("Sollen die Sortier-Präfixe von " + pending.Count + " Reward(s) im Menü '" + eval.TargetMenuName + "' entfernt werden?")
                : ("Sollen " + pending.Count + " Reward(s) im Menü '" + eval.TargetMenuName + "' in exakter GUI-Reihenfolge umbenannt werden?"));
            confirmSb.AppendLine("Hinweis: Die Twitch Reward-IDs bleiben dabei zu 100 % unverändert!");
            confirmSb.AppendLine();
            int showMax = Math.Min(12, pending.Count);
            for (int i = 0; i < showMax; i++)
                confirmSb.AppendLine("• " + FormatTitleForLog(pending[i].OldTitle) + "  →  " + FormatTitleForLog(pending[i].NewTitle));
            if (pending.Count > showMax)
                confirmSb.AppendLine("... und " + (pending.Count - showMax) + " weitere.");

            string dlgTitle = stripOnly ? "Präfixe entfernen" : "Rewards umbenennen (ID bleibt erhalten)";
            if (MessageBox.Show(win, confirmSb.ToString(), dlgTitle, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            simBusy = true;
            int delaySnap = working.EnableDelayMs;
            string menuIdSnap = simCurrentMenuId;
            string menuNameSnap = eval.TargetMenuName;
            txtStatus.Text = stripOnly
                ? ("🧹 Entferne Präfixe bei " + pending.Count + " Reward(s) auf Twitch...")
                : ("🏷️ Benenne " + pending.Count + " Reward(s) auf Twitch um (ID bleibt unverändert)...");

            ThreadPool.QueueUserWorkItem(delegate
            {
                ExecuteRewardRenamePlan(plan, delaySnap, out int renamed, out int skipped, out int errors, out List<string> renameLog);
                List<RewardSnapshot> refreshed = LoadLiveStreamerBotRewards(out string _);
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    simBusy = false;
                    if (isWindowClosed) return;
                    simRewards = refreshed;
                    MenuEvaluationResult updatedEval = EvaluateMenuState(working, menuIdSnap, simRewards);
                    drawSimulatorResult(updatedEval, false);
                    populateRewardDropdowns();

                    var resultSb = new StringBuilder();
                    resultSb.AppendLine(stripOnly
                        ? "🧹 PRÄFIXE ENTFERNT (IDs unverändert)"
                        : "🏷️ REWARDS UMBENANNT (IDs unverändert)");
                    resultSb.AppendLine("Menü: " + menuNameSnap);
                    resultSb.AppendLine("Umbenannt: " + renamed + " | Übersprungen: " + skipped + " | Fehler: " + errors);
                    resultSb.AppendLine();
                    for (int i = 0; i < renameLog.Count; i++)
                        resultSb.AppendLine(renameLog[i]);
                    txtSimLog.Text = resultSb.ToString().TrimEnd();
                    txtStatus.Text = (stripOnly ? "🧹 " : "🏷️ ") + renamed + " Reward(s) erfolgreich umbenannt" + (errors > 0 ? (" (" + errors + " Fehler)") : "") + " — Reward-IDs unverändert.";
                }));
            });
        };

        cmbSimPrefixMode.SelectionChanged += delegate
        {
            if (isBindingUi) return;
            syncWorkingHeaderFields();
            if (simLoadedOnce)
            {
                MenuEvaluationResult preview = EvaluateMenuState(working, simCurrentMenuId, simRewards);
                drawSimulatorResult(preview, false);
            }
        };
        btnSimRenameOrder.Click += delegate { runRewardRenameBatch(false); };
        btnSimStripPrefixes.Click += delegate { runRewardRenameBatch(true); };
        btnSimLoad.Click += delegate { reloadLiveRewardsForSim(); };
        btnSimReset.Click += delegate { renderSimulator(""); };
        btnSimApplyOrder.Click += delegate { runLiveSimulatorApply(simCurrentMenuId, true); };
        btnSimResetOrder.Click += delegate
        {
            RewardSubmenuConfig sub = FindSubmenuById(working, simCurrentMenuId);
            if (sub != null) sub.RewardOrder = new List<string>();
            else working.MainRewardOrder = new List<string>();
            MenuEvaluationResult preview = EvaluateMenuState(working, simCurrentMenuId, simRewards);
            drawSimulatorResult(preview, false);
            txtStatus.Text = "↺ Sortierung für dieses Menü zurückgesetzt (zum Sichern auf 'Speichern' klicken).";
        };
        btnSimShowAll.Click += delegate
        {
            if (simRewards.Count == 0) simRewards = LoadLiveStreamerBotRewards(out string _);
            var byGroup = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < simRewards.Count; i++)
            {
                string g = string.IsNullOrEmpty(simRewards[i].Group) ? "(ohne Gruppe)" : simRewards[i].Group;
                if (!byGroup.ContainsKey(g)) byGroup[g] = new List<string>();
                byGroup[g].Add(simRewards[i].Title + (simRewards[i].IsOurs ? "" : " [extern]"));
            }
            var sb = new StringBuilder();
            sb.AppendLine("📊 ALLE STREAMER.BOT REWARDS (" + simRewards.Count + "):");
            foreach (var kv in byGroup)
            {
                sb.AppendLine("\n[" + kv.Key + "] (" + kv.Value.Count + ")");
                for (int i = 0; i < kv.Value.Count; i++)
                    sb.AppendLine("  • " + kv.Value[i]);
            }
            txtSimLog.Text = sb.ToString();
        };

        // Tab 3 Language events
        bool suppressMsg = false;
        Action updateChatPreview = delegate
        {
            txtChatPreview.Text = (txtMsgEditor.Text ?? "")
                .Replace("%menu%", "🎵 Ocarina")
                .Replace("%user%", "Link")
                .Replace("%currentVersion%", ScriptVersion)
                .Replace("%latestVersion%", "1.0.1")
                .Replace("%filePath%", @"plugins\sbot_rewardmenu\updates\1.0.1\update.sb")
                .Replace("%url%", GitHubRepoUrl);
        };
        Action loadSelectedMsg = delegate
        {
            if (listMsgs.SelectedItem == null) return;
            string key = listMsgs.SelectedItem.ToString();
            string curLang = cmbLang.SelectedItem != null ? cmbLang.SelectedItem.ToString() : currentUiLang;
            lblEditKey.Text = UiText("lang_editor_title", currentUiLang) + " " + key;
            suppressMsg = true;
            if (curLang == "custom" && working.CustomMessages.TryGetValue(key, out string cv) && !string.IsNullOrEmpty(cv))
                txtMsgEditor.Text = cv;
            else
                txtMsgEditor.Text = GetBuiltInMessage(key, curLang == "custom" ? "en" : curLang);
            suppressMsg = false;
            updateChatPreview();
        };
        listMsgs.SelectionChanged += delegate { loadSelectedMsg(); };
        cmbLang.SelectionChanged += delegate
        {
            if (cmbLang.SelectedItem != null)
            {
                working.Language = NormalizeLanguage(cmbLang.SelectedItem.ToString());
                if (!isBindingUi && applyGuiLanguage != null) applyGuiLanguage(working.Language);
            }
            loadSelectedMsg();
        };
        txtMsgEditor.TextChanged += delegate
        {
            if (suppressMsg || listMsgs.SelectedItem == null) return;
            working.CustomMessages[listMsgs.SelectedItem.ToString()] = txtMsgEditor.Text ?? "";
            if (cmbLang.SelectedItem == null || cmbLang.SelectedItem.ToString() != "custom")
                cmbLang.SelectedItem = "custom";
            updateChatPreview();
        };
        btnLoadTemplate.Click += delegate
        {
            string src = (cmbLang.SelectedItem != null && cmbLang.SelectedItem.ToString() != "custom") ? cmbLang.SelectedItem.ToString() : "en";
            for (int i = 0; i < MessageKeys.Length; i++) working.CustomMessages[MessageKeys[i]] = GetBuiltInMessage(MessageKeys[i], src);
            working.Language = "custom";
            cmbLang.SelectedItem = "custom";
            loadSelectedMsg();
        };
        btnResetTexts.Click += delegate { working.CustomMessages.Clear(); loadSelectedMsg(); };

        // Tab 4 Update events
        int updateCheckSeq = 0;

        Action updateRadioBorders = delegate
        {
            bool isDev = rbChanDev.IsChecked == true;
            bdChanStable.BorderBrush = !isDev ? brush(145, 70, 255) : brush(50, 50, 66);
            bdChanDev.BorderBrush = isDev ? brush(145, 70, 255) : brush(50, 50, 66);
        };

        Action<string> styleUpdateBanner = delegate (string state)
        {
            if (state == "ok")
            {
                bdUpdBanner.Background = brush(20, 43, 32);
                bdUpdBanner.BorderBrush = brush(34, 197, 94);
                txtUpdBannerVer.Foreground = brush(74, 222, 128);
                txtUpdBannerRemote.Foreground = brush(134, 239, 172);
                txtUpdResult.Foreground = brush(208, 245, 224);
            }
            else if (state == "outdated")
            {
                bdUpdBanner.Background = brush(46, 22, 27);
                bdUpdBanner.BorderBrush = brush(239, 68, 68);
                txtUpdBannerVer.Foreground = brush(248, 113, 113);
                txtUpdBannerRemote.Foreground = brush(252, 165, 165);
                txtUpdResult.Foreground = brush(254, 202, 202);
            }
            else
            {
                bdUpdBanner.Background = brush(46, 36, 20);
                bdUpdBanner.BorderBrush = brush(245, 158, 11);
                txtUpdBannerVer.Foreground = brush(252, 211, 77);
                txtUpdBannerRemote.Foreground = brush(252, 211, 77);
                txtUpdResult.Foreground = brush(253, 230, 138);
            }
        };

        Action<string, bool> runAsyncUpdateCheck = delegate (string selChan, bool showFooterStatus)
        {
            string ch = string.Equals(selChan, "stable", StringComparison.OrdinalIgnoreCase) ? "stable" : "dev";
            string chLabel = ch == "dev" ? "DEV" : "STABLE";
            int mySeq = ++updateCheckSeq;

            styleUpdateBanner("unknown");
            txtUpdBannerVer.Text = "v" + ScriptVersion + " (" + chLabel + ")";
            txtUpdBannerRemote.Text = UiText("upd_remote_checking", currentUiLang);
            txtUpdResult.Text = UiText("upd_status_checking", currentUiLang);
            if (showFooterStatus)
                txtStatus.Text = "Prüfe auf Updates (" + chLabel + ")...";

            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateCheckResult res;
                try
                {
                    res = PerformUpdateCheck(ch);
                }
                catch (Exception ex)
                {
                    res = new UpdateCheckResult { Success = false, Channel = ch, ErrorMessage = SanitizeLogText(ex.Message) };
                }

                if (isWindowClosed) return;
                try
                {
                    win.Dispatcher.Invoke(new Action(delegate
                    {
                        if (isWindowClosed || mySeq != updateCheckSeq) return;
                        txtUpdBannerVer.Text = "v" + ScriptVersion + " (" + chLabel + ")";
                        if (!res.Success)
                        {
                            string err = SanitizeLogText(string.IsNullOrWhiteSpace(res.ErrorMessage) ? "GitHub nicht erreichbar" : res.ErrorMessage);
                            styleUpdateBanner("unknown");
                            txtUpdBannerRemote.Text = UiText("upd_remote_unknown", currentUiLang);
                            txtUpdResult.Text = UiTextFmt("upd_status_unknown", currentUiLang, err);
                            if (showFooterStatus)
                                txtStatus.Text = "Update-Prüfung fehlgeschlagen.";
                        }
                        else
                        {
                            string rawVer = string.IsNullOrWhiteSpace(res.DisplayVersion) ? "unbekannt" : res.DisplayVersion.Trim();
                            string remoteVer = rawVer.StartsWith("v", StringComparison.OrdinalIgnoreCase) || rawVer == "unbekannt" ? rawVer : ("v" + rawVer);
                            string _uRemClean = (remoteVer ?? "").Trim();
                            if (_uRemClean.StartsWith("vdev-", StringComparison.OrdinalIgnoreCase)) _uRemClean = _uRemClean.Substring(1);
                            bool _uIsDev = (rbChanDev != null && rbChanDev.IsChecked == true) || _uRemClean.StartsWith("dev-", StringComparison.OrdinalIgnoreCase);
                            if (_uIsDev)
                            {
                                string _uRemSha = _uRemClean.StartsWith("dev-", StringComparison.OrdinalIgnoreCase) ? _uRemClean.Substring(4).Trim() : ((_uRemClean.LastIndexOf('(') >= 0 && _uRemClean.LastIndexOf(')') > _uRemClean.LastIndexOf('(') + 1) ? _uRemClean.Substring(_uRemClean.LastIndexOf('(') + 1, _uRemClean.LastIndexOf(')') - _uRemClean.LastIndexOf('(') - 1).Trim() : _uRemClean); if (_uRemSha.Length > 7) _uRemSha = _uRemSha.Substring(0, 7);
                                string _uLocSha = "";
                                try { _uLocSha = (CPH.GetGlobalVar<string>(VarInstalledDevSha, true) ?? "").Trim(); } catch { }
                                _uLocSha = ResolveInstalledDevShaWithFolderFallback(_uLocSha); string _uLocShort = _uLocSha.Length >= 7 ? _uLocSha.Substring(0, 7).ToLowerInvariant() : (_uLocSha.Length > 0 ? _uLocSha.ToLowerInvariant() : "unbekannt");
                                txtUpdBannerVer.Text = "v" + ScriptVersion + " • Commit " + _uLocShort + " (DEV)";
                                txtUpdBannerRemote.Text = "Remote-Version: v" + ScriptVersion + " • Commit " + _uRemSha + " (DEV)";
                            }
                            else
                            {
                                txtUpdBannerVer.Text = "v" + ScriptVersion + " (STABLE)";
                                txtUpdBannerRemote.Text = "Remote-Version: " + (_uRemClean == "unbekannt" || _uRemClean.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? _uRemClean : ("v" + _uRemClean));
                            }
                            if (res.UpdateAvailable)
                            {
                                styleUpdateBanner("outdated");
                                txtUpdResult.Text = UiText("upd_status_outdated", currentUiLang);
                                if (showFooterStatus)
                                    txtStatus.Text = "Update: " + remoteVer;
                            }
                            else
                            {
                                styleUpdateBanner("ok");
                                txtUpdResult.Text = UiText("upd_status_ok", currentUiLang);
                                if (showFooterStatus)
                                    txtStatus.Text = "OK (" + remoteVer + ")";
                            }
                        }
                    }));
                }
                catch { }
            });
        };

        rbChanStable.Checked += delegate
        {
            updateRadioBorders();
            if (!isBindingUi) runAsyncUpdateCheck("stable", false);
        };
        rbChanDev.Checked += delegate
        {
            updateRadioBorders();
            if (!isBindingUi) runAsyncUpdateCheck("dev", false);
        };

        Action refreshTokenStatus = delegate
        {
            try
            {
                string tokenPath = Path.Combine(GetDataDirectory(), GitHubTokenFileName);
                if (File.Exists(tokenPath))
                {
                    string raw = File.ReadAllText(tokenPath, Encoding.UTF8).Trim();
                    if (raw.StartsWith(DpapiSecretPrefix, StringComparison.Ordinal))
                    {
                        txtTokenStatus.Text = "🔒 Gespeichert in data\\github_token.txt (Windows DPAPI verschlüsselt)";
                        txtTokenStatus.Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                        return;
                    }
                    if (!string.IsNullOrEmpty(raw))
                    {
                        txtTokenStatus.Text = "⚠️ Klartext in data\\github_token.txt gefunden (wird beim Prüfen migriert)";
                        txtTokenStatus.Foreground = new SolidColorBrush(Color.FromRgb(252, 211, 77));
                        return;
                    }
                }
                string envTok = Environment.GetEnvironmentVariable(GitHubTokenEnvVar);
                if (!string.IsNullOrWhiteSpace(envTok))
                {
                    txtTokenStatus.Text = "🌐 Aktiv über Umgebungsvariable " + GitHubTokenEnvVar;
                    txtTokenStatus.Foreground = new SolidColorBrush(Color.FromRgb(134, 239, 172));
                    return;
                }
                txtTokenStatus.Text = "Kein Token hinterlegt (nur für private Repos oder höhere API-Limits nötig)";
                txtTokenStatus.Foreground = new SolidColorBrush(Color.FromRgb(154, 154, 176));
            }
            catch { }
        };
        try { GetOptionalGitHubToken(); } catch { }
        refreshTokenStatus();

        btnSaveToken.Click += delegate
        {
            string entered = SanitizeLogText(pwdGitHubToken.Password ?? "").Trim();
            if (string.IsNullOrEmpty(entered))
            {
                MessageBox.Show(win, "Bitte einen gültigen GitHub-Token eingeben (oder 'Entfernen' klicken).", "GitHub-Token", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (SaveSecretFile(GitHubTokenFileName, entered))
            {
                pwdGitHubToken.Password = "";
                refreshTokenStatus();
                txtStatus.Text = "🔒 GitHub-Token DPAPI-verschlüsselt gespeichert.";
            }
            else
            {
                MessageBox.Show(win, "Token konnte nicht gespeichert werden. Details siehe Streamer.bot-Log.", "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        btnClearToken.Click += delegate
        {
            if (SaveSecretFile(GitHubTokenFileName, ""))
            {
                pwdGitHubToken.Password = "";
                refreshTokenStatus();
                txtStatus.Text = "🗑️ GitHub-Token entfernt.";
            }
        };

        btnCheckUpd.Click += delegate
        {
            string ch = rbChanDev.IsChecked == true ? "dev" : "stable";
            runAsyncUpdateCheck(ch, true);
        };
        Action saveGuiSettingsSilent = null;

        btnDlUpd.Click += delegate
        {
            string ch = rbChanDev.IsChecked == true ? "dev" : "stable";
            UpdateDownloadResult dl = PerformUpdateDownload(true, false, ch, ch == "stable");
            styleUpdateBanner(dl.Success ? "ok" : "outdated");
            if (!dl.Success)
            {
                txtUpdResult.Text = "❌ Download fehlgeschlagen: " + dl.ErrorMessage;
                MessageBox.Show(win, "Update-Download fehlgeschlagen:\n" + dl.ErrorMessage, "Update fehlgeschlagen", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                if (!dl.CopiedToClipboard && !string.IsNullOrEmpty(dl.FilePath) && File.Exists(dl.FilePath))
                {
                    try { Clipboard.SetText(File.ReadAllText(dl.FilePath, Encoding.UTF8)); } catch { }
                }
                if (saveGuiSettingsSilent != null) saveGuiSettingsSilent();
                string version = "v" + dl.DisplayVersion;
                string msg = UiTextFmt("upd_dl_ready_msg", currentUiLang, version, FormatChatSafePath(dl.FilePath, false));
                txtUpdResult.Text = "✅ " + FormatChatSafePath(dl.FilePath, false);
                MessageBox.Show(win, msg, UiText("upd_dl_ready_title", currentUiLang), MessageBoxButton.OK, MessageBoxImage.Information);
                win.Close();
            }
        };
        btnRollback.Click += delegate
        {
            rbChanStable.IsChecked = true;
            working.UpdateChannel = "stable";
            UpdateDownloadResult dl = PerformUpdateDownload(true, false, "stable", true);
            styleUpdateBanner(dl.Success ? "ok" : "outdated");
            if (!dl.Success)
            {
                txtUpdResult.Text = "❌ Rollback fehlgeschlagen: " + dl.ErrorMessage;
                MessageBox.Show(win, "Rollback fehlgeschlagen:\n" + dl.ErrorMessage, "Rollback fehlgeschlagen", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                if (!dl.CopiedToClipboard && !string.IsNullOrEmpty(dl.FilePath) && File.Exists(dl.FilePath))
                {
                    try { Clipboard.SetText(File.ReadAllText(dl.FilePath, Encoding.UTF8)); } catch { }
                }
                if (saveGuiSettingsSilent != null) saveGuiSettingsSilent();
                string version = "v" + dl.DisplayVersion;
                string msg = UiTextFmt("upd_dl_ready_msg", currentUiLang, version, FormatChatSafePath(dl.FilePath, false));
                txtUpdResult.Text = "⏪ " + version + ": " + FormatChatSafePath(dl.FilePath, false);
                MessageBox.Show(win, msg, UiText("upd_rb_ready_title", currentUiLang), MessageBoxButton.OK, MessageBoxImage.Information);
                win.Close();
            }
        };
        btnOpenUpdDir.Click += delegate
        {
            string dir = Path.GetFullPath(GetUpdateOutputDirectory());
            Directory.CreateDirectory(dir);
            try { Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true }); } catch { }
        };

        // Tab 5 Live Status
        Action refreshLiveStatus = delegate
        {
            string activeId = GetGlobalStringRaw(VarActiveMenuId);
            RewardSubmenuConfig activeSub = FindSubmenuById(working, activeId);
            bool inSub = activeSub != null;
            txtLiveBadge.Text = inSub ? activeSub.DisplayName.ToUpperInvariant() : UiText("sys_badge_main", currentUiLang);
            ellLiveDot.Fill = inSub ? brush(169, 112, 255) : brush(34, 197, 94);
            txtLiveBadge.Foreground = inSub ? brush(196, 155, 255) : brush(74, 222, 128);
            txtLiveBox.Text =
                "Menu: " + (inSub ? (activeSub.DisplayName + " (" + activeSub.Id + ")") : UiText("t2_btn_main", currentUiLang)) + "\n" +
                "Submenus: " + working.Submenus.Count + "\n" +
                "GitHub Token: " + (string.IsNullOrEmpty(GetOptionalGitHubToken()) ? "—" : "OK");
        };
        var liveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        liveTimer.Tick += delegate { refreshLiveStatus(); };
        liveTimer.Start();
        win.Closed += delegate { liveTimer.Stop(); };

        btnOpenPluginDir.Click += delegate
        {
            string dir = Path.GetFullPath(GetPluginRootDirectory());
            Directory.CreateDirectory(dir);
            try { Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true }); } catch { }
        };
        btnOpenDataDir.Click += delegate
        {
            string dir = Path.GetFullPath(GetDataDirectory());
            Directory.CreateDirectory(dir);
            try { Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true }); } catch { }
        };
        btnOpenBackupsDir.Click += delegate
        {
            string dir = Path.GetFullPath(GetSettingsBackupDirectory());
            Directory.CreateDirectory(dir);
            try { Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true }); } catch { }
        };
        btnMigrate.Click += delegate
        {
            MessageBox.Show(win, UiText("sys_mig_none_msg", currentUiLang), UiText("sys_mig_title", currentUiLang), MessageBoxButton.OK, MessageBoxImage.Information);
        };
        btnForceMain.Click += delegate
        {
            ReturnToMainMenu();
            refreshLiveStatus();
            txtStatus.Text = "Live auf Hauptmenü zurückgesetzt.";
        };

        // Tab 6 Changelog
        string currentLogMode = string.Equals(working.UpdateChannel, "stable", StringComparison.OrdinalIgnoreCase) ? "stable" : "dev";
        var changelogCache = new Dictionary<string, List<ChangelogEntry>>(StringComparer.OrdinalIgnoreCase);
        bool changelogLoading = false;

        Action<string, List<ChangelogEntry>, string> renderChangelog = delegate (string mode, List<ChangelogEntry> entries, string err)
        {
            pnlChangelogList.Children.Clear();
            string src = GitHubRepoOwner + "/" + GitHubRepoName + (mode == "dev" ? " (Branch: dev)" : " (Releases)");
            if (!string.IsNullOrEmpty(err))
            {
                txtChangelogMeta.Text = "Quelle: " + src + "  •  Fehler";
                pnlChangelogList.Children.Add(new TextBlock { Text = err, Foreground = brush(255, 180, 180), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4) });
                return;
            }
            txtChangelogMeta.Text = "Quelle: " + src + "  •  " + entries.Count + " Einträge  •  Stand: " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            for (int i = 0; i < entries.Count; i++)
            {
                ChangelogEntry e = entries[i];
                string eUrl = !string.IsNullOrWhiteSpace(e.Url) ? e.Url : GitHubRepoUrl;
                string badgeText = string.IsNullOrWhiteSpace(e.Badge) ? (mode == "dev" ? "COMMIT" : "RELEASE") : e.Badge.Trim().ToUpperInvariant();
                SolidColorBrush bBg = brush(34, 34, 46);
                SolidColorBrush bBd = brush(78, 78, 102);
                SolidColorBrush bFg = brush(210, 210, 228);
                if (badgeText == "FIX") { bBg = brush(20, 50, 34); bBd = brush(34, 197, 94); bFg = brush(74, 222, 128); }
                else if (badgeText == "FEAT" || badgeText == "RELEASE") { bBg = brush(46, 34, 72); bBd = brush(145, 70, 255); bFg = brush(196, 155, 255); }

                var hdr = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 6) };
                var ob = new Button { Content = "↗ GitHub", Style = (Style)win.FindResource("DarkButton"), Padding = new Thickness(10, 3, 10, 3), FontSize = 11.5 };
                DockPanel.SetDock(ob, Dock.Right);
                ob.Click += delegate { try { Process.Start(new ProcessStartInfo(eUrl) { UseShellExecute = true }); } catch { } };
                hdr.Children.Add(ob);

                var meta = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var badge = new Border { Background = bBg, BorderBrush = bBd, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 8, 0) };
                badge.Child = new TextBlock { Text = badgeText, Foreground = bFg, FontSize = 10.5, FontWeight = FontWeights.Bold };
                meta.Children.Add(badge);
                if (!string.IsNullOrEmpty(e.RefCode))
                    meta.Children.Add(new TextBlock { Text = e.RefCode, Foreground = brush(167, 139, 250), FontFamily = new FontFamily("Consolas"), FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                if (!string.IsNullOrEmpty(e.DateText))
                    meta.Children.Add(new TextBlock { Text = e.DateText, Foreground = brush(140, 140, 165), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
                DockPanel.SetDock(meta, Dock.Left);
                hdr.Children.Add(meta);

                var cs = new StackPanel();
                cs.Children.Add(hdr);
                cs.Children.Add(new TextBlock { Text = e.Title, Foreground = brush(240, 240, 248), FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrEmpty(e.Details))
                    cs.Children.Add(new TextBlock { Text = e.Details, Foreground = brush(165, 165, 188), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
                pnlChangelogList.Children.Add(new Border { Background = brush(23, 23, 30), BorderBrush = brush(52, 52, 68), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8), Child = cs });
            }
        };
        Action<string, bool> loadChangelog = delegate (string mode, bool force)
        {
            currentLogMode = mode == "stable" ? "stable" : "dev";
            if (!force && changelogCache.TryGetValue(currentLogMode, out List<ChangelogEntry> cached)) { renderChangelog(currentLogMode, cached, ""); return; }
            if (changelogLoading) return;
            changelogLoading = true;
            btnLogRefresh.IsEnabled = false;
            string req = currentLogMode;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<ChangelogEntry> list = FetchRepositoryChangelog(req, out string err);
                if (isWindowClosed) return;
                try
                {
                    win.Dispatcher.Invoke(new Action(delegate
                    {
                        changelogLoading = false;
                        btnLogRefresh.IsEnabled = true;
                        if (string.IsNullOrEmpty(err)) changelogCache[req] = list;
                        if (currentLogMode == req) renderChangelog(req, list, err);
                    }));
                }
                catch { }
            });
        };
        onChangelogTabSelected = delegate { loadChangelog(currentLogMode, false); };
        btnLogDev.Click += delegate { loadChangelog("dev", false); };
        btnLogStable.Click += delegate { loadChangelog("stable", false); };
        btnLogRefresh.Click += delegate { loadChangelog(currentLogMode, true); };
        btnLogOpenGitHub.Click += delegate
        {
            try { Process.Start(new ProcessStartInfo(currentLogMode == "dev" ? GitHubDevCommitsWebUrl : GitHubReleasesWebUrl) { UseShellExecute = true }); } catch { }
        };

        // Bind initial settings
        Action<RewardMenuSettings> bindToUi = delegate (RewardMenuSettings s)
        {
            isBindingUi = true;
            try
            {
                chkEnabled.IsChecked = s.Enabled;
                txtMainGroups.Text = s.MainGroups ?? "Allgemein";
                txtMainTitles.Text = s.MainTitles ?? "";
                txtBackTitle.Text = s.BackButtonTitle ?? "Zurück";
                chkOnlyOwned.IsChecked = s.OnlyManageOwnedRewards;
                chkOnlyKnown.IsChecked = s.OnlyManageKnownGroups;
                chkNotifySwitch.IsChecked = s.NotifyChatOnSwitch;
                chkAutoRefund.IsChecked = s.AutoRefundNavigation;
                txtEnableDelayMs.Text = s.EnableDelayMs.ToString(CultureInfo.InvariantCulture);
                cmbSimPrefixMode.SelectedIndex = string.Equals(s.RenamePrefixMode, "invisible", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                refreshSubmenuList();
                loadSelectedSubmenu();

                cmbLang.SelectedItem = s.Language ?? "de";
                if (cmbLang.SelectedIndex < 0) cmbLang.SelectedIndex = 0;
                if (listMsgs.SelectedIndex < 0 && listMsgs.Items.Count > 0) listMsgs.SelectedIndex = 0;
                loadSelectedMsg();

                bool isDev = string.Equals(s.UpdateChannel, "dev", StringComparison.OrdinalIgnoreCase);
                rbChanDev.IsChecked = isDev;
                rbChanStable.IsChecked = !isDev;
                updateRadioBorders();
                chkAutoUpd.IsChecked = s.CheckForUpdates;
                chkNotifyChat.IsChecked = s.UpdateNotifyChat;
                chkDebug.IsChecked = s.DebugMode;
                txtUpdBannerVer.Text = $"v{ScriptVersion} ({s.UpdateChannel.ToUpperInvariant()})";
                applyChanBadge(s.UpdateChannel);
                refreshLiveStatus();
            }
            finally
            {
                isBindingUi = false;
            }
        };
        applyGuiLanguage = delegate (string lang)
        {
            currentUiLang = ResolveGuiLanguage(lang);
            ApplyGuiLanguageToTree(win, currentUiLang);
            applyChanBadge(working.UpdateChannel);
            win.Title = $"{UiText("hdr_title", currentUiLang)} — v{ScriptVersion} ({working.UpdateChannel.ToUpperInvariant()})";
            rebuildPluginVarCategories();
            refreshLiveStatus();
            loadSelectedMsg();
            txtStatus.Text = UiTextFmt("status_ready", currentUiLang, FormatChatSafePath(GetSettingsFilePath(), false));
        };

        bindToUi(working);
        applyGuiLanguage(working.Language);
        runAsyncUpdateCheck(working.UpdateChannel, false);
        populateRewardDropdowns();

        // Footer events
        btnCancel.Click += delegate { win.Close(); };
        btnDefaults.Click += delegate
        {
            if (MessageBox.Show(win, UiText("msg_defaults_confirm", currentUiLang), UiText("msg_defaults_title", currentUiLang), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            working = RewardMenuSettings.CreateDefaults();
            working.Language = NormalizeLanguage(working.Language);
            bindToUi(working);
            applyGuiLanguage(working.Language);
        };
        saveGuiSettingsSilent = delegate
        {
            syncWorkingHeaderFields();
            working.Language = cmbLang.SelectedItem != null ? NormalizeLanguage(cmbLang.SelectedItem.ToString()) : DetectSystemLanguage();
            working.UpdateChannel = rbChanDev.IsChecked == true ? "dev" : "stable";
            working.CheckForUpdates = chkAutoUpd.IsChecked == true;
            working.UpdateNotifyChat = chkNotifyChat.IsChecked == true;
            working.DebugMode = chkDebug.IsChecked == true;
            working.Normalize();
            SaveSettingsWithBackup(working, true);
        };
        btnSave.Click += delegate
        {
            syncWorkingHeaderFields();
            working.Language = cmbLang.SelectedItem != null ? NormalizeLanguage(cmbLang.SelectedItem.ToString()) : DetectSystemLanguage();
            working.UpdateChannel = rbChanDev.IsChecked == true ? "dev" : "stable";
            working.CheckForUpdates = chkAutoUpd.IsChecked == true;
            working.UpdateNotifyChat = chkNotifyChat.IsChecked == true;
            working.DebugMode = chkDebug.IsChecked == true;
            working.Normalize();

            if (SaveSettingsWithBackup(working, true))
            {
                applyGuiLanguage(working.Language);
                applyChanBadge(working.UpdateChannel);
                win.Title = $"{UiText("hdr_title", currentUiLang)} — v{ScriptVersion} ({working.UpdateChannel.ToUpperInvariant()})";
                txtUpdBannerVer.Text = $"v{ScriptVersion} ({working.UpdateChannel.ToUpperInvariant()})";
                txtStatus.Text = UiTextFmt("status_saved", currentUiLang, DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
                refreshLiveStatus();
            }
            else
            {
                MessageBox.Show(win, UiText("msg_save_err", currentUiLang), UiText("msg_save_err_title", currentUiLang), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };

        return win;
    }

    private string ResolveInstalledDevShaWithFolderFallback(string rawSha)
    {
        string s = (rawSha ?? "").Trim().ToLowerInvariant();
        if (s.StartsWith("dev-", StringComparison.Ordinal)) s = s.Substring(4).Trim();
        if (string.IsNullOrEmpty(s))
        {
            try
            {
                string updDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "plugins", GitHubRepoName, "updates");
                if (Directory.Exists(updDir))
                {
                    string latestDir = null;
                    DateTime latestWt = DateTime.MinValue;
                    string[] dirs = Directory.GetDirectories(updDir, "dev-*");
                    for (int di = 0; di < dirs.Length; di++)
                    {
                        DateTime wt = Directory.GetLastWriteTimeUtc(dirs[di]);
                        if (wt > latestWt) { latestWt = wt; latestDir = Path.GetFileName(dirs[di]); }
                    }
                    if (!string.IsNullOrEmpty(latestDir) && latestDir.Length > 4)
                        s = latestDir.Substring(4).Trim().ToLowerInvariant();
                }
            }
            catch { }
        }
        return s.Length > 7 ? s.Substring(0, 7) : s;
    }

    // -------------------------------------------------------------------------
    // Responsives Masonry-Kachel-Panel (3 -> 2 -> 1 Spalte, 100% Height)
    // -------------------------------------------------------------------------
    private sealed class MasonryPanel : Panel
    {
        public double MinColumnWidth { get; set; }
        public int MaxColumns { get; set; }
        public double Spacing { get; set; }

        public MasonryPanel()
        {
            MinColumnWidth = 340.0;
            MaxColumns = 3;
            Spacing = 14.0;
        }

        private int GetColumnCount(double availableWidth, int visibleCount)
        {
            int maxAllowed = MaxColumns < 1 ? 1 : MaxColumns;
            if (visibleCount > 0 && visibleCount < maxAllowed)
                maxAllowed = visibleCount;
            if (double.IsInfinity(availableWidth) || double.IsNaN(availableWidth) || availableWidth <= 0)
                return maxAllowed;
            double step = (MinColumnWidth > 1.0 ? MinColumnWidth : 340.0) + Spacing;
            int cols = (int)Math.Floor((availableWidth + Spacing) / step);
            if (cols < 1) cols = 1;
            if (cols > maxAllowed) cols = maxAllowed;
            return cols;
        }

        private static int FindShortestColumn(double[] heights)
        {
            int best = 0;
            double bestVal = heights[0];
            for (int i = 1; i < heights.Length; i++)
            {
                if (heights[i] < bestVal) { bestVal = heights[i]; best = i; }
            }
            return best;
        }

        private static double FindMaxHeight(double[] heights)
        {
            double maxVal = 0.0;
            for (int i = 0; i < heights.Length; i++)
                if (heights[i] > maxVal) maxVal = heights[i];
            return maxVal;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            int visibleCount = 0;
            for (int i = 0; i < InternalChildren.Count; i++)
                if (InternalChildren[i].Visibility != Visibility.Collapsed) visibleCount++;

            int cols = GetColumnCount(availableSize.Width, visibleCount);
            bool infW = double.IsInfinity(availableSize.Width) || double.IsNaN(availableSize.Width);
            double colWidth = infW ? MinColumnWidth : Math.Floor((availableSize.Width - Spacing * (cols - 1)) / cols);
            if (colWidth < 120.0) colWidth = 120.0;

            double[] colHeights = new double[cols];
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                UIElement child = InternalChildren[i];
                if (child.Visibility == Visibility.Collapsed) continue;
                child.Measure(new Size(colWidth, double.PositiveInfinity));
                int shortest = FindShortestColumn(colHeights);
                if (colHeights[shortest] > 0.0) colHeights[shortest] += Spacing;
                colHeights[shortest] += child.DesiredSize.Height;
            }

            double totalW = infW ? cols * colWidth + Spacing * (cols - 1) : availableSize.Width;
            return new Size(totalW, FindMaxHeight(colHeights));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            int visibleCount = 0;
            for (int i = 0; i < InternalChildren.Count; i++)
                if (InternalChildren[i].Visibility != Visibility.Collapsed) visibleCount++;

            int cols = GetColumnCount(finalSize.Width, visibleCount);
            double colWidth = Math.Floor((finalSize.Width - Spacing * (cols - 1)) / cols);
            if (colWidth < 120.0) colWidth = 120.0;

            var colItems = new List<UIElement>[cols];
            for (int c = 0; c < cols; c++) colItems[c] = new List<UIElement>();

            double[] colHeights = new double[cols];
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                UIElement child = InternalChildren[i];
                if (child.Visibility == Visibility.Collapsed) continue;
                int shortest = FindShortestColumn(colHeights);
                if (colHeights[shortest] > 0.0) colHeights[shortest] += Spacing;
                colHeights[shortest] += child.DesiredSize.Height;
                colItems[shortest].Add(child);
            }

            double maxColHeight = FindMaxHeight(colHeights);
            double targetHeight = maxColHeight;
            if (!double.IsInfinity(finalSize.Height) && !double.IsNaN(finalSize.Height) && finalSize.Height > targetHeight)
                targetHeight = finalSize.Height;

            for (int c = 0; c < cols; c++)
            {
                List<UIElement> list = colItems[c];
                if (list.Count == 0) continue;
                double x = c * (colWidth + Spacing);
                double y = 0.0;
                double extra = targetHeight - colHeights[c];
                if (extra < 0.0) extra = 0.0;

                for (int k = 0; k < list.Count; k++)
                {
                    UIElement child = list[k];
                    double h = child.DesiredSize.Height;
                    if (k == list.Count - 1) h += extra;
                    child.Arrange(new Rect(x, y, colWidth, h));
                    y += h + Spacing;
                }
            }

            return new Size(finalSize.Width, targetHeight);
        }
    }

    private static MasonryPanel ConvertContainerToMasonry(FrameworkElement container, double minColumnWidth = 340.0, int maxColumns = 3, double spacing = 14.0)
    {
        if (container == null) return null;
        Panel sourcePanel = container as Panel;
        ScrollViewer targetSv = container as ScrollViewer;
        if (targetSv != null)
            sourcePanel = targetSv.Content as Panel;
        if (sourcePanel == null) return null;

        var rawItems = new List<UIElement>();
        for (int i = 0; i < sourcePanel.Children.Count; i++)
            rawItems.Add(sourcePanel.Children[i]);
        sourcePanel.Children.Clear();

        var cards = new List<UIElement>();
        for (int i = 0; i < rawItems.Count; i++)
        {
            StackPanel sp = rawItems[i] as StackPanel;
            if (sp != null && sp.Children.Count > 0)
            {
                bool allBorders = true;
                for (int j = 0; j < sp.Children.Count; j++)
                    if (!(sp.Children[j] is Border)) { allBorders = false; break; }
                if (allBorders)
                {
                    var sub = new List<UIElement>();
                    for (int j = 0; j < sp.Children.Count; j++) sub.Add(sp.Children[j]);
                    sp.Children.Clear();
                    cards.AddRange(sub);
                    continue;
                }
            }
            cards.Add(rawItems[i]);
        }

        var masonry = new MasonryPanel
        {
            MinColumnWidth = minColumnWidth,
            MaxColumns = maxColumns,
            Spacing = spacing,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 0, 4, 8)
        };

        for (int i = 0; i < cards.Count; i++)
        {
            FrameworkElement fe = cards[i] as FrameworkElement;
            if (fe != null)
            {
                fe.Width = double.NaN;
                fe.VerticalAlignment = VerticalAlignment.Stretch;
                fe.Margin = new Thickness(0);
            }
            masonry.Children.Add(cards[i]);
        }

        if (targetSv != null)
        {
            targetSv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            targetSv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            targetSv.Content = masonry;
            return masonry;
        }

        Grid hostGrid = container as Grid;
        if (hostGrid != null)
        {
            hostGrid.ColumnDefinitions.Clear();
            hostGrid.RowDefinitions.Clear();
            var sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = masonry
            };
            hostGrid.Children.Add(sv);
        }
        return masonry;
    }
}
