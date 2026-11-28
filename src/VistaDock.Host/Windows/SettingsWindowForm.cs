using System.Drawing;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using VistaDock.Core.Configuration;
using VistaDock.Core.Diagnostics;
using VistaDock.Core.Services;
using VistaDock.Host.Dock;
using VistaDock.Host.Interop;
using VistaDock.Host.Shell;

namespace VistaDock.Host.Windows;

/// <summary>
/// Dedicated Windows Vista Aero Settings window hosting WebView2 settings UI
/// plus native Windows file/folder/icon pickers and config import/export dialogs.
/// </summary>
public sealed class SettingsWindowForm : Form
{
    private readonly AppPaths _paths;
    private readonly LocalLogger _logger;
    private readonly CoreWebView2Environment _sharedEnvironment;
    private readonly DockController _controller;
    private readonly WebView2 _webView;
    private bool _webViewReady;

    public SettingsWindowForm(
        AppPaths paths,
        LocalLogger logger,
        CoreWebView2Environment sharedEnvironment,
        DockController controller)
    {
        _paths = paths;
        _logger = logger;
        _sharedEnvironment = sharedEnvironment;
        _controller = controller;

        Text = "VistaDock Settings";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(860, 580);
        Size = new Size(960, 660);
        BackColor = Color.FromArgb(228, 240, 252);
        Font = new Font("Segoe UI", 9.5f);

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(228, 240, 252)
        };
        Controls.Add(_webView);

        _controller.StateSynced += OnControllerStateSynced;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int pref = NativeMethods.DWMWCP_ROUND;
        _ = NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _ = InitializeWebViewAsync();
    }

    public bool IsWebViewReady => _webViewReady;

    public async Task CapturePreviewAsync(string outputPngPath)
    {
        if (!_webViewReady || _webView.CoreWebView2 is null) return;
        await using var fs = File.Create(outputPngPath);
        await _webView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
    }

    public void PushFullState()
    {
        if (!_webViewReady || _webView.CoreWebView2 is null) return;
        var json = _controller.BuildSettingsPayloadJson();
        _webView.CoreWebView2.PostWebMessageAsJson($"{{\"type\":\"settingsState\",\"payload\":{json}}}");
    }

    private void OnControllerStateSynced()
    {
        if (!IsDisposed && IsHandleCreated)
        {
            BeginInvoke(PushFullState);
        }
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            await _webView.EnsureCoreWebView2Async(_sharedEnvironment);
            var core = _webView.CoreWebView2;

            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;

            var uiDir = Path.Combine(AppContext.BaseDirectory, "ui");
            var assetsDir = Path.Combine(AppContext.BaseDirectory, "assets");
            core.SetVirtualHostNameToFolderMapping("vistadock.local", uiDir, CoreWebView2HostResourceAccessKind.Allow);
            core.SetVirtualHostNameToFolderMapping("vistadock-assets.local", assetsDir, CoreWebView2HostResourceAccessKind.Allow);
            core.SetVirtualHostNameToFolderMapping("vistadock-cache.local", _paths.IconCacheDirectory, CoreWebView2HostResourceAccessKind.Allow);
            core.SetVirtualHostNameToFolderMapping("vistadock-custom.local", _paths.CustomAssetsDirectory, CoreWebView2HostResourceAccessKind.Allow);

            core.NavigationStarting += (_, args) =>
            {
                if (!args.Uri.StartsWith(IconExtractionService.AppOrigin, StringComparison.OrdinalIgnoreCase))
                {
                    args.Cancel = true;
                }
            };
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.WebMessageReceived += OnWebMessageReceived;

            core.Navigate($"{IconExtractionService.AppOrigin}/settings.html");
        }
        catch (Exception ex)
        {
            _logger.Error("Failed initializing Settings WebView2", ex);
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        var raw = args.WebMessageAsJson;
        if (raw.StartsWith('"'))
        {
            raw = JsonSerializer.Deserialize<string>(raw) ?? string.Empty;
        }

        if (!IpcValidator.TryParseSettingsMessage(raw, out var validated, out var err) || validated is null)
        {
            _logger.Warn($"Rejected settings IPC: {err}");
            return;
        }

        switch (validated.Action)
        {
            case "settingsReady":
                _webViewReady = true;
                PushFullState();
                break;

            case "updateConfig":
                _controller.ApplyConfigPatch(validated.Payload);
                break;

            case "applyThemePreset":
                if (validated.Payload.TryGetProperty("theme", out var themeProp) &&
                    themeProp.ValueKind == JsonValueKind.String)
                {
                    _controller.ApplyThemePreset(themeProp.GetString() ?? DockThemes.ClassicAeroBlue);
                }
                break;

            case "resetSettings":
                _controller.ResetAppearanceAndBehaviourOnly();
                break;

            case "restoreDefaults":
                _controller.RestoreFactoryDefaults();
                break;

            case "browseForApp":
                HandleBrowseAppOrFile(validated.Payload, appsOnly: true);
                break;

            case "browseForFile":
                HandleBrowseAppOrFile(validated.Payload, appsOnly: false);
                break;

            case "browseForFolder":
                HandleBrowseFolder(validated.Payload);
                break;

            case "browseForIcon":
                HandleBrowseIcon(validated.Payload);
                break;

            case "exportConfig":
                HandleExportConfig();
                break;

            case "importConfig":
                HandleImportConfig();
                break;

            case "addSection":
                if (validated.Payload.TryGetProperty("name", out var secName) && secName.ValueKind == JsonValueKind.String)
                {
                    _controller.AddSection(secName.GetString() ?? "New Section");
                }
                break;

            case "renameSection":
                if (validated.Payload.TryGetProperty("sectionId", out var rSecId) &&
                    validated.Payload.TryGetProperty("name", out var rName))
                {
                    _controller.RenameSection(rSecId.GetString() ?? string.Empty, rName.GetString() ?? string.Empty);
                }
                break;

            case "deleteSection":
                if (validated.Payload.TryGetProperty("sectionId", out var dSecId))
                {
                    _controller.DeleteSection(dSecId.GetString() ?? string.Empty);
                }
                break;

            case "addItemManual":
                _controller.AddItemFromPayload(validated.Payload);
                break;

            case "removeItem":
                if (validated.Payload.TryGetProperty("sectionId", out var remSec) &&
                    validated.Payload.TryGetProperty("itemId", out var remItem))
                {
                    _controller.RemoveItem(remSec.GetString() ?? string.Empty, remItem.GetString() ?? string.Empty);
                }
                break;

            case "moveItem":
                _controller.MoveItemFromPayload(validated.Payload);
                break;

            case "openDockReposition":
                _controller.ToggleRepositionMode();
                break;

            case "quitApp":
                Application.Exit();
                break;
        }
    }

    private void HandleBrowseAppOrFile(JsonElement payload, bool appsOnly)
    {
        var sectionId = payload.TryGetProperty("sectionId", out var s) ? s.GetString() : "apps";
        using var ofd = new OpenFileDialog
        {
            Title = appsOnly ? "Select Application or Shortcut" : "Select File",
            Filter = appsOnly
                ? "Applications & Shortcuts (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*"
                : "All files (*.*)|*.*",
            DereferenceLinks = false
        };
        if (ofd.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(ofd.FileName))
        {
            _controller.AddPathsToSection(sectionId ?? "apps", [ofd.FileName], insertIndex: null);
        }
    }

    private void HandleBrowseFolder(JsonElement payload)
    {
        var sectionId = payload.TryGetProperty("sectionId", out var s) ? s.GetString() : "files";
        using var fbd = new FolderBrowserDialog
        {
            Description = "Select Folder to Add to VistaDock",
            UseDescriptionForTitle = true
        };
        if (fbd.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
        {
            _controller.AddPathsToSection(sectionId ?? "files", [fbd.SelectedPath], insertIndex: null);
        }
    }

    private void HandleBrowseIcon(JsonElement payload)
    {
        if (!payload.TryGetProperty("sectionId", out var sProp) ||
            !payload.TryGetProperty("itemId", out var iProp))
        {
            return;
        }
        using var ofd = new OpenFileDialog
        {
            Title = "Choose Custom Icon",
            Filter = "Icons & Images (*.ico;*.png;*.svg;*.exe)|*.ico;*.png;*.svg;*.exe|All files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(ofd.FileName))
        {
            _controller.SetItemIcon(sProp.GetString() ?? string.Empty, iProp.GetString() ?? string.Empty, ofd.FileName);
        }
    }

    private void HandleExportConfig()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Export VistaDock Configuration",
            Filter = "JSON Configuration (*.json)|*.json",
            FileName = "vistadock-config.json"
        };
        if (sfd.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(sfd.FileName))
        {
            var json = _controller.ExportConfigJson();
            File.WriteAllText(sfd.FileName, json);
            NotifyToast("Configuration exported successfully.");
        }
    }

    private void HandleImportConfig()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Import VistaDock Configuration",
            Filter = "JSON Configuration (*.json)|*.json"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(ofd.FileName)) return;

        var json = File.ReadAllText(ofd.FileName);
        if (_controller.TryImportConfigJson(json, out var err))
        {
            NotifyToast("Configuration imported and applied.");
        }
        else
        {
            MessageBox.Show(this, $"Could not import configuration:\n\n{err}", "VistaDock Import Error",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void NotifyToast(string text)
    {
        if (!_webViewReady || _webView.CoreWebView2 is null) return;
        var json = JsonSerializer.Serialize(new { type = "toast", payload = new { text } }, ConfigStore.SerializerOptions);
        _webView.CoreWebView2.PostWebMessageAsJson(json);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _controller.StateSynced -= OnControllerStateSynced;
            _webView.Dispose();
        }
        base.Dispose(disposing);
    }
}
