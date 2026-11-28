using VistaDock.Core.Services;

namespace VistaDock.Core.Tests;

public sealed class IpcValidatorTests
{
    [Fact]
    public void TryParseDockMessage_AcceptsAllowlistedAction()
    {
        const string json = """{"action":"launchItem","payload":{"sectionId":"apps","itemId":"a1"}}""";
        bool ok = IpcValidator.TryParseDockMessage(json, out var msg, out var err);

        Assert.True(ok, err);
        Assert.NotNull(msg);
        Assert.Equal("launchItem", msg!.Action);
        Assert.Equal("apps", msg.Payload.GetProperty("sectionId").GetString());
    }

    [Fact]
    public void TryParseDockMessage_RejectsUnknownOrDangerousAction()
    {
        const string json = """{"action":"execPowerShell","payload":{"cmd":"whoami"}}""";
        bool ok = IpcValidator.TryParseDockMessage(json, out var msg, out var err);

        Assert.False(ok);
        Assert.Null(msg);
        Assert.Contains("not allowlisted", err);
    }

    [Fact]
    public void TryParseSettingsMessage_AcceptsSettingsActionsAndRejectsMalformedJson()
    {
        Assert.True(IpcValidator.TryParseSettingsMessage("""{"action":"settingsReady","payload":{}}""", out _, out _));
        Assert.True(IpcValidator.TryParseDockMessage("""{"action":"removeItemFromDock","payload":{"sectionId":"apps","itemId":"a1"}}""", out _, out _));
        Assert.False(IpcValidator.TryParseSettingsMessage("not-json", out _, out _));
    }
}
