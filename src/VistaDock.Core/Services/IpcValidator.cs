using System.Text.Json;

namespace VistaDock.Core.Services;

public sealed record ValidatedIpcMessage(string Action, JsonElement Payload);

/// <summary>
/// Strict allowlist validator for WebView2 -> Host JSON IPC messages.
/// Prevents arbitrary command execution or malformed payload crashes.
/// </summary>
public static class IpcValidator
{
    public static readonly HashSet<string> AllowedDockActions = new(StringComparer.Ordinal)
    {
        "rendererReady",
        "launchItem",
        "openContextMenu",
        "openEmptyContextMenu",
        "reorderItem",
        "toggleSectionCollapse",
        "dropFiles",
        "hoverStateChanged",
        "updateHitRegion",
        "updateShelfMetrics",
        "dragRepositionStep",
        "dragRepositionCommit",
        "openSettings",
        "addSeparatorAt",
        "removeItemFromDock"
    };

    public static readonly HashSet<string> AllowedSettingsActions = new(StringComparer.Ordinal)
    {
        "settingsReady",
        "updateConfig",
        "applyThemePreset",
        "resetSettings",
        "restoreDefaults",
        "browseForApp",
        "browseForFile",
        "browseForFolder",
        "browseForIcon",
        "exportConfig",
        "importConfig",
        "addSection",
        "renameSection",
        "deleteSection",
        "addItemManual",
        "removeItem",
        "moveItem",
        "openDockReposition",
        "quitApp"
    };

    public static bool TryParseDockMessage(string rawJson, out ValidatedIpcMessage? message, out string error) =>
        TryParse(rawJson, AllowedDockActions, out message, out error);

    public static bool TryParseSettingsMessage(string rawJson, out ValidatedIpcMessage? message, out string error) =>
        TryParse(rawJson, AllowedSettingsActions, out message, out error);

    public static bool TryParse(
        string rawJson,
        IReadOnlySet<string> allowlist,
        out ValidatedIpcMessage? message,
        out string error)
    {
        message = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            error = "Empty IPC payload.";
            return false;
        }

        if (rawJson.Length > 256 * 1024)
        {
            error = "IPC payload exceeds 256 KB limit.";
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "IPC message must be a JSON object.";
                return false;
            }

            if (!doc.RootElement.TryGetProperty("action", out var actionProp) ||
                actionProp.ValueKind != JsonValueKind.String)
            {
                error = "IPC message missing string 'action'.";
                return false;
            }

            var action = actionProp.GetString() ?? string.Empty;
            if (!allowlist.Contains(action))
            {
                error = $"IPC action '{action}' is not allowlisted.";
                return false;
            }

            JsonElement payloadClone;
            if (doc.RootElement.TryGetProperty("payload", out var payloadEl))
            {
                payloadClone = payloadEl.Clone();
            }
            else
            {
                payloadClone = doc.RootElement.Clone();
            }

            message = new ValidatedIpcMessage(action, payloadClone);
            return true;
        }
        catch (Exception ex)
        {
            error = $"Invalid IPC JSON: {ex.Message}";
            return false;
        }
    }
}
