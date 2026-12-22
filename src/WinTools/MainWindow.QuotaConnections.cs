using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinTools.Services;

namespace WinTools;

public sealed partial class MainWindow
{
    private CancellationTokenSource? _codexConnect, _claudeConnect, _antigravityConnect;
    private ClaudeOAuthProtocol? _claudeFlow;
    private readonly CancellationTokenSource _quotaWindowLifetime = new();
    private bool _checkingCodex, _checkingClaude, _checkingAntigravity;

    private void InitializeQuotaConnections()
    {
        Closed += (_, _) =>
        {
            _quotaWindowLifetime.Cancel();
            _codexConnect?.Cancel();
            _claudeConnect?.Cancel();
            _antigravityConnect?.Cancel();
            _claudeFlow = null;
        };
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated || _claudeFlow == null) return;
            ConnectionStatus("claude", _claudeFlow.IsExpired ? "本次授权已超时，请重新点击浏览器授权。" : "粘贴授权码后，点击“完成连接”。");
        };
    }

    private void ConnectionStatus(string provider, string text) => TaskbarControl<SettingsCard>(provider switch
    {
        "codex" => "CodexConnectionCard",
        "antigravity" => "AntigravityConnectionCard",
        _ => "ClaudeConnectionCard"
    }).Description = text;

    internal async void QuotaConnect_Click(object sender, RoutedEventArgs e)
    {
        var provider = ((Button)sender).Tag as string;
        if (provider == "claude")
        {
            if (_checkingClaude) return;
            if (_claudeFlow is { IsExpired: false })
            {
                ConnectionStatus("claude", "本次授权仍在等待，请粘贴授权码完成连接，或先取消再重新授权。");
                return;
            }
            try
            {
                var flow = new ClaudeOAuthProtocol();
                QuotaBrowser.Open(flow.AuthorizationUrl);
                _claudeFlow = flow;
                TaskbarControl<PasswordBox>("ClaudeAuthorizationCode").Password = "";
                TaskbarControl<StackPanel>("ClaudeCodeEntry").Visibility = Visibility.Visible;
                ConnectionStatus("claude", "等待授权 · 完成后粘贴授权码");
            }
            catch (Exception ex) { ConnectionStatus("claude", ConnectionError(ex)); }
            return;
        }

        if (provider == "antigravity")
        {
            if (_antigravityConnect != null || _checkingAntigravity) return;
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_quotaWindowLifetime.Token);
            _antigravityConnect = cancellation;
            SetAntigravityBusy(true);
            TaskbarControl<Button>("AntigravityCancelButton").Visibility = Visibility.Visible;
            ConnectionStatus("antigravity", "等待授权 · 完成后自动检测");
            try
            {
                await Task.Run(() => AntigravityQuotaReader.LoginAsync(cancellation.Token));
                cancellation.Token.ThrowIfCancellationRequested();
                if (!_quotaWindowLifetime.IsCancellationRequested)
                {
                    (App.Current as App)?.BringWindowToForeground();
                    await DetectConnectionAsync("antigravity");
                }
            }
            catch (Exception ex) { if (!_quotaWindowLifetime.IsCancellationRequested) ConnectionStatus("antigravity", ConnectionError(ex)); }
            finally
            {
                _antigravityConnect = null;
                if (!_quotaWindowLifetime.IsCancellationRequested)
                {
                    SetAntigravityBusy(false);
                    TaskbarControl<Button>("AntigravityCancelButton").Visibility = Visibility.Collapsed;
                }
            }
            return;
        }

        if (_codexConnect != null || _checkingCodex) return;
        using var codexCancellation = CancellationTokenSource.CreateLinkedTokenSource(_quotaWindowLifetime.Token);
        _codexConnect = codexCancellation;
        TaskbarControl<Button>("CodexConnectButton").IsEnabled = false;
        TaskbarControl<Button>("CodexCheckButton").IsEnabled = false;
        TaskbarControl<Button>("CodexCancelButton").Visibility = Visibility.Visible;
        ConnectionStatus("codex", "等待授权 · 完成后自动检测");
        try
        {
            await Task.Run(() => CodexQuotaReader.LoginAsync(QuotaBrowser.Open, codexCancellation.Token));
            codexCancellation.Token.ThrowIfCancellationRequested();
            if (!_quotaWindowLifetime.IsCancellationRequested) { (App.Current as App)?.BringWindowToForeground(); await DetectConnectionAsync("codex"); }
        }
        catch (Exception ex) { if (!_quotaWindowLifetime.IsCancellationRequested) ConnectionStatus("codex", ConnectionError(ex)); }
        finally
        {
            _codexConnect = null;
            if (!_quotaWindowLifetime.IsCancellationRequested)
            {
                TaskbarControl<Button>("CodexConnectButton").IsEnabled = true;
                TaskbarControl<Button>("CodexCheckButton").IsEnabled = true;
                TaskbarControl<Button>("CodexCancelButton").Visibility = Visibility.Collapsed;
            }
        }
    }

    internal async void QuotaCheck_Click(object sender, RoutedEventArgs e) => await DetectConnectionAsync(((Button)sender).Tag as string ?? "claude");

    private async Task DetectConnectionAsync(string provider)
    {
        if (provider == "codex" ? _checkingCodex : provider == "antigravity" ? _checkingAntigravity : _checkingClaude) return;
        if (provider == "codex") _checkingCodex = true;
        else if (provider == "antigravity") _checkingAntigravity = true;
        else _checkingClaude = true;
        var button = TaskbarControl<Button>(provider switch
        {
            "codex" => "CodexCheckButton",
            "antigravity" => "AntigravityCheckButton",
            _ => "ClaudeCheckButton"
        });
        button.IsEnabled = false;
        ConnectionStatus(provider, "正在刷新…");
        try
        {
            var snapshot = provider switch
            {
                "codex" => await Task.Run(() => CodexQuotaReader.ReadAsync(_quotaWindowLifetime.Token)),
                "antigravity" => await Task.Run(() => AntigravityQuotaReader.ReadAsync(_quotaWindowLifetime.Token)),
                _ => await Task.Run(() => ClaudeAccountService.ReadAsync(_quotaWindowLifetime.Token))
            };
            if (_quotaWindowLifetime.IsCancellationRequested) return;
            var prefix = provider switch { "codex" => "Codex", "antigravity" => "AGY", _ => "Claude" };
            var cardName = provider switch { "codex" => "CodexConnectionCard", "antigravity" => "AntigravityConnectionCard", _ => "ClaudeConnectionCard" };
            ConnectionStatus(provider, snapshot.Text.Replace(prefix, "").Trim());
            ToolTipService.SetToolTip(TaskbarControl<SettingsCard>(cardName), snapshot.Detail);
            if (provider == "codex") (App.Current as App)?.TaskbarInfo?.SetCodexSnapshot(snapshot);
            else if (provider == "antigravity") (App.Current as App)?.TaskbarInfo?.SetAntigravitySnapshot(snapshot);
            else (App.Current as App)?.TaskbarInfo?.SetClaudeSnapshot(snapshot);
        }
        catch (Exception ex) { if (!_quotaWindowLifetime.IsCancellationRequested) ConnectionStatus(provider, ConnectionError(ex)); }
        finally
        {
            if (provider == "codex") _checkingCodex = false;
            else if (provider == "antigravity") _checkingAntigravity = false;
            else _checkingClaude = false;
            button.IsEnabled = true;
        }
    }

    internal async void ClaudeComplete_Click(object sender, RoutedEventArgs e)
    {
        if (_checkingClaude || _claudeFlow == null) return;
        var flow = _claudeFlow;
        var input = TaskbarControl<PasswordBox>("ClaudeAuthorizationCode");
        var code = input.Password;
        input.Password = "";
        _checkingClaude = true;
        SetClaudeBusy(true);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_quotaWindowLifetime.Token);
        _claudeConnect = cancellation;
        ConnectionStatus("claude", "正在连接…");
        try
        {
            var snapshot = await Task.Run(() => ClaudeAccountService.ConnectAsync(flow, code, cancellation.Token));
            if (_quotaWindowLifetime.IsCancellationRequested) return;
            _claudeFlow = null;
            TaskbarControl<StackPanel>("ClaudeCodeEntry").Visibility = Visibility.Collapsed;
            ConnectionStatus("claude", snapshot.Text.Replace("Claude", "").Trim());
            ToolTipService.SetToolTip(TaskbarControl<SettingsCard>("ClaudeConnectionCard"), snapshot.Detail);
            (App.Current as App)?.TaskbarInfo?.SetClaudeSnapshot(snapshot);
        }
        catch (Exception ex) { if (!_quotaWindowLifetime.IsCancellationRequested) ConnectionStatus("claude", ConnectionError(ex)); }
        finally { _claudeConnect = null; _checkingClaude = false; SetClaudeBusy(false); }
    }

    private void SetClaudeBusy(bool busy)
    {
        foreach (var name in new[] { "ClaudeConnectButton", "ClaudeCheckButton", "ClaudeDisconnectButton", "ClaudeCompleteButton" }) TaskbarControl<Button>(name).IsEnabled = !busy;
    }

    private void SetAntigravityBusy(bool busy)
    {
        foreach (var name in new[] { "AntigravityConnectButton", "AntigravityCheckButton", "AntigravityDisconnectButton" }) TaskbarControl<Button>(name).IsEnabled = !busy;
    }

    internal void QuotaCancel_Click(object sender, RoutedEventArgs e)
    {
        var provider = ((Button)sender).Tag as string;
        if (provider == "codex") { _codexConnect?.Cancel(); return; }
        if (provider == "antigravity") { _antigravityConnect?.Cancel(); return; }
        _claudeConnect?.Cancel();
        _claudeFlow = null;
        TaskbarControl<PasswordBox>("ClaudeAuthorizationCode").Password = "";
        TaskbarControl<StackPanel>("ClaudeCodeEntry").Visibility = Visibility.Collapsed;
        ConnectionStatus("claude", "已取消连接");
    }

    internal async void ClaudeDisconnect_Click(object sender, RoutedEventArgs e)
    {
        if (_checkingClaude) return;
        _checkingClaude = true;
        SetClaudeBusy(true);
        try
        {
            await Task.Run(ClaudeAccountService.DisconnectAsync);
            _claudeFlow = null;
            TaskbarControl<PasswordBox>("ClaudeAuthorizationCode").Password = "";
            TaskbarControl<StackPanel>("ClaudeCodeEntry").Visibility = Visibility.Collapsed;
            ConnectionStatus("claude", "已断开连接");
            (App.Current as App)?.TaskbarInfo?.SetClaudeSnapshot(new("Claude 额度暂不可用", "尚未连接 Claude"));
        }
        catch (Exception ex) { ConnectionStatus("claude", ConnectionError(ex)); }
        finally { _checkingClaude = false; SetClaudeBusy(false); }
    }

    internal async void AntigravityDisconnect_Click(object sender, RoutedEventArgs e)
    {
        if (_checkingAntigravity || _antigravityConnect != null) return;
        _checkingAntigravity = true;
        SetAntigravityBusy(true);
        try
        {
            await Task.Run(() => AntigravityQuotaReader.LogoutAsync(_quotaWindowLifetime.Token));
            if (_quotaWindowLifetime.IsCancellationRequested) return;
            ConnectionStatus("antigravity", "已断开连接");
            ToolTipService.SetToolTip(TaskbarControl<SettingsCard>("AntigravityConnectionCard"), null);
            (App.Current as App)?.TaskbarInfo?.SetAntigravitySnapshot(new("AGY 额度暂不可用", "尚未连接 Antigravity"));
        }
        catch (Exception ex) { if (!_quotaWindowLifetime.IsCancellationRequested) ConnectionStatus("antigravity", ConnectionError(ex)); }
        finally { _checkingAntigravity = false; SetAntigravityBusy(false); }
    }

    // Never surface raw HTTP responses, authorization URLs or credential-store errors.
    private static string ConnectionError(Exception ex) => ex switch
    {
        OperationCanceledException => "操作已取消或超时，请重新连接或检测。",
        InvalidOperationException => ex.Message,
        HttpRequestException => "网络连接失败，请检查网络后重试。",
        _ => "验证失败，请重试；若仍失败，请检查安装、Windows 凭据存储或服务是否可用。"
    };
}
