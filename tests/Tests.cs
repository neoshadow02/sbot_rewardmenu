using System;
using System.Collections.Generic;
using System.Reflection;

public class MockUserVarValue<T>
{
    public string UserId { get; set; }
    public string UserName { get; set; }
    public string VariableName { get; set; }
    public T Value { get; set; }
}

public class MockGroupUser
{
    public string Id { get; set; }
    public string UserId { get; set; }
    public string Username { get; set; }
    public string UserName { get; set; }
    public string Name { get; set; }
}

public class MockTwitchUserInfo
{
    public string UserId { get; set; }
    public string UserLogin { get; set; }
    public string UserName { get; set; }
}

public class MockTwitchReward
{
    public string Id { get; set; }
    public string Title { get; set; }
    public int Cost { get; set; }
    public bool Enabled { get; set; }
    public bool Paused { get; set; }
    public string Group { get; set; }
    public bool IsOurs { get; set; }
}

public class MockCPH
{
    public Dictionary<string, object> Globals = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, object> Args = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    public List<string> Broadcasts = new List<string>();
    public List<string> RunActions = new List<string>();
    public List<string> Logs = new List<string>();

    public bool TryGetArg(string key, out object value) { return Args.TryGetValue(key, out value); }
    public bool TryGetArg<T>(string key, out T value)
    {
        if (Args.TryGetValue(key, out object v) && v is T) { value = (T)v; return true; }
        value = default(T);
        return false;
    }
    public void SetArgument(string key, object value) { Args[key] = value; }
    public T GetGlobalVar<T>(string key, bool persisted = true)
    {
        if (Globals.TryGetValue(key, out object v) && v is T) return (T)v;
        return default(T);
    }
    public void SetGlobalVar(string key, object value, bool persisted = true) { Globals[key] = value; }
    public void UnsetGlobalVar(string key, bool persisted = true) { Globals.Remove(key); }
    public T GetTwitchUserVar<T>(string userName, string varName, bool persisted = true) { return default(T); }
    public T GetTwitchUserVarById<T>(string userId, string varName, bool persisted = true) { return default(T); }
    public List<MockUserVarValue<T>> GetTwitchUsersVar<T>(string varName, bool persisted = true) { return new List<MockUserVarValue<T>>(); }
    public void SetTwitchUserVar(string userName, string varName, object value, bool persisted = true) { }
    public void SetTwitchUserVarById(string userId, string varName, object value, bool persisted = true) { }
    public void UnsetTwitchUserVar(string userName, string varName, bool persisted = true) { }
    public void UnsetTwitchUserVarById(string userId, string varName, bool persisted = true) { }
    public List<MockGroupUser> UsersInGroup(string groupName) { return new List<MockGroupUser>(); }
    public MockTwitchUserInfo TwitchGetBroadcaster() { return new MockTwitchUserInfo { UserId = "0", UserLogin = "broadcaster", UserName = "Broadcaster" }; }
    public MockTwitchUserInfo TwitchGetExtendedUserInfoByLogin(string userLogin) { return null; }
    public MockTwitchUserInfo TwitchGetExtendedUserInfoById(string userId) { return null; }
    public void WebsocketBroadcastJson(string json) { Broadcasts.Add(json); }
    public void WebsocketBroadcastString(string data) { Broadcasts.Add(data); }
    public bool RunAction(string actionName, bool runImmediately = true) { RunActions.Add(actionName); return true; }
    public bool RunActionById(string actionId, bool runImmediately = true) { RunActions.Add(actionId); return true; }
    public void SendMessage(string msg, bool bot = true, bool fallback = true) { Logs.Add("CHAT: " + msg); }
    public void SendAction(string action, bool bot = true, bool fallback = true) { Logs.Add("ACTION: " + action); }
    public void SendWhisper(string userName, string message, bool bot = true) { Logs.Add("WHISPER: " + message); }
    public void TwitchReplyToMessage(string message, string replyId, bool bot = true, bool fallback = true) { Logs.Add("REPLY: " + message); }
    public void LogInfo(string msg) { Logs.Add("INFO: " + msg); }
    public void LogWarn(string msg) { Logs.Add("WARN: " + msg); }
    public void LogError(string msg) { Logs.Add("ERROR: " + msg); }
    public void LogDebug(string msg) { Logs.Add("DEBUG: " + msg); }
    public void LogVerbose(string msg) { Logs.Add("VERBOSE: " + msg); }
    public void Wait(int milliseconds) { }
    public void EnableTimer(string timerName) { }
    public void DisableTimer(string timerName) { }
    public void EnableAction(string actionName) { }
    public void DisableAction(string actionName) { }
    public void EnableCommand(string id) { }
    public void DisableCommand(string id) { }
    public void PlaySound(string fileName, float volume = 1.0f, bool finishBeforeContinuing = false) { }
    public void ObsSetGdiText(string scene, string source, string text, int connection = 0) { }
    public void ObsSetSourceVisibility(string scene, string source, bool visible, int connection = 0) { }
    public bool ObsIsConnected(int connection = 0) { return false; }
    public bool ActionExists(string actionName) { return false; }
    public void EnableTimerById(string timerId) { }
    public void DisableTimerById(string timerId) { }
    public void SetTimerInterval(string timerId, int interval) { }
    public T GetYouTubeUserVar<T>(string userName, string varName, bool persisted = true) { return default(T); }
    public void SetYouTubeUserVar(string userName, string varName, object value, bool persisted = true) { }
    public List<MockTwitchReward> TwitchGetRewards() { return new List<MockTwitchReward>(); }
    public void EnableReward(string rewardId) { }
    public void DisableReward(string rewardId) { }
    public bool UpdateRewardTitle(string rewardId, string title) { return true; }
    public bool TwitchRedemptionCancel(string rewardId, string redemptionId) { return true; }
    public void ObsSetFilterState(string scene, string source, string filter, int state, int connection = 0) { }
    public void ObsSetFilterState(string scene, string filter, int state, int connection = 0) { }
    public object GetInfo() { return null; }
}

public class MockCPHBase
{
    public MockCPH CPH = new MockCPH();
    public Dictionary<string, object> args = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
}

public class TestablePlugin : CPHInline
{
    public string MockOsCulture = "de-DE";
    protected override string GetOsCultureName() { return MockOsCulture; }
    public string TestDetectSystemLanguage() { return DetectSystemLanguage(); }
    public string TestResolveGuiLanguage(string lang) { return ResolveGuiLanguage(lang); }
    public string TestUiText(string key, string lang) { return UiText(key, lang); }
}

public static class Program
{
    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new Exception("ASSERT FAILED: " + msg);
        Console.WriteLine("[PASS] " + msg);
    }

    public static int Main()
    {
        var plugin = new TestablePlugin();
        Assert(plugin != null, "sbot_rewardmenu CPHInline instantiated");

        var executeMethod = typeof(CPHInline).GetMethod("Execute", BindingFlags.Public | BindingFlags.Instance);
        Assert(executeMethod != null, "sbot_rewardmenu Execute() method exists");

        var saveMethod = typeof(CPHInline).GetMethod("SaveSettingsWithBackup", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
        Assert(saveMethod != null, "sbot_rewardmenu SaveSettingsWithBackup() method exists");

        // Multilingual OS auto-detection + custom->en GUI base test
        var osCases = new Dictionary<string, string>
        {
            ["de-DE"] = "de",
            ["en-US"] = "en",
            ["es-ES"] = "es",
            ["fr-FR"] = "fr",
            ["pt-BR"] = "pt-br",
            ["pt-PT"] = "pt-br",
            ["tr-TR"] = "tr",
            ["nl-NL"] = "nl",
            ["pl-PL"] = "pl",
            ["ja-JP"] = "en"
        };
        foreach (var kv in osCases)
        {
            plugin.MockOsCulture = kv.Key;
            Assert(plugin.TestDetectSystemLanguage() == kv.Value, "OS culture " + kv.Key + " -> " + kv.Value);
        }
        Assert(plugin.TestResolveGuiLanguage("custom") == "en", "custom GUI base resolves to en");
        Assert(plugin.TestUiText("btn_save", "custom") == "💾 Save", "custom GUI Save button uses en");
        Assert(plugin.TestUiText("btn_save", "fr") == "💾 Enregistrer", "fr GUI Save button uses fr");
        Assert(plugin.TestUiText("btn_save", "de") == "💾 Speichern", "de GUI Save button uses de");

        Console.WriteLine("ALL sbot_rewardmenu TESTS PASSED!");
        return 0;
    }
}