using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WinTools.Services;

/// <summary>Read-only Antigravity CLI (<c>agy</c>) quota reader. Never opens a model turn or reads credentials directly.</summary>
internal static class AntigravityQuotaReader
{
    private const string UnavailableText = "AGY 额度暂不可用";

    internal static string? FindExecutable()
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var trimmed = directory.Trim('"');
            if (string.IsNullOrWhiteSpace(trimmed)) continue;
            var path = Path.Combine(trimmed, "agy.exe");
            if (File.Exists(path)) return path;
        }
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agy", "bin", "agy.exe"),
        };
        foreach (var candidate in candidates)
            if (File.Exists(candidate)) return candidate;
        return null;
    }

    internal static async Task LoginAsync(CancellationToken cancellationToken)
    {
        var executable = FindExecutable() ?? throw new InvalidOperationException("未找到 Antigravity CLI (agy)，请先安装 agy CLI。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var token = timeout.Token;
        using var process = CreateProcess(executable, "login");
        process.Start();
        using var cancel = token.Register(() => KillQuietly(process));
        var stdoutTask = process.StandardOutput.ReadToEndAsync(token);
        var stderrTask = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token);
            try { await Task.WhenAll(stdoutTask, stderrTask); } catch (OperationCanceledException) { }
            if (process.ExitCode != 0)
                throw new InvalidOperationException("Antigravity 授权未完成，请确认网络和系统代理可用后重新连接。");
        }
        finally
        {
            KillQuietly(process);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    internal static async Task LogoutAsync(CancellationToken cancellationToken)
    {
        var executable = FindExecutable();
        if (executable == null) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        using var process = CreateProcess(executable, "logout");
        process.Start();
        using var cancel = token.Register(() => KillQuietly(process));
        var stdoutTask = process.StandardOutput.ReadToEndAsync(token);
        var stderrTask = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token);
            try { await Task.WhenAll(stdoutTask, stderrTask); } catch (OperationCanceledException) { }
        }
        finally
        {
            KillQuietly(process);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    internal static async Task<QuotaSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        var executable = FindExecutable() ?? throw new InvalidOperationException("未找到 Antigravity CLI (agy)，请先安装并登录 agy CLI");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        var token = timeout.Token;
        using var process = CreateProcess(executable, "usage --json");
        process.Start();
        using var cancel = token.Register(() => KillQuietly(process));
        var stdoutTask = process.StandardOutput.ReadToEndAsync(token);
        var stderrTask = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token);
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                var combined = stdout + "\n" + stderr;
                if (combined.Contains("login", StringComparison.OrdinalIgnoreCase)
                    || combined.Contains("auth", StringComparison.OrdinalIgnoreCase)
                    || combined.Contains("sign in", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Antigravity 尚未登录，请点击“连接”或在终端运行 agy login");
                throw new InvalidOperationException("Antigravity 额度读取失败，请确认已登录且网络可用");
            }
            return ParseOutput(stdout);
        }
        finally
        {
            KillQuietly(process);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    internal static QuotaSnapshot ParseOutput(string output)
    {
        var json = ExtractJsonObject(output);
        if (json == null)
            throw new InvalidOperationException("Antigravity 未返回有效的额度数据，请升级 agy CLI 或重试");
        using var document = JsonDocument.Parse(json);
        return Parse(document.RootElement);
    }

    private static string? ExtractJsonObject(string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var trimmed = output.Trim();
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}')) return trimmed;
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        return start >= 0 && end > start ? trimmed[start..(end + 1)] : null;
    }

    internal static QuotaSnapshot Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return new(UnavailableText, "当前账户未提供 Antigravity 额度");

        if (HasErrorStatus(root)
            || (root.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.Object && HasErrorStatus(cmd)))
            throw new InvalidOperationException("Antigravity 额度读取失败，请确认已使用 Google 账户登录（API Key 模式不提供订阅额度）");

        if (!TryFindGroups(root, out var groups) || groups.ValueKind != JsonValueKind.Array)
            return new(UnavailableText, "当前账户未提供 Antigravity 额度窗口");

        var parsedGroups = new List<(string Name, bool IsGemini, List<(int Order, string Text, string Detail)> Buckets)>();
        foreach (var group in groups.EnumerateArray())
        {
            if (group.ValueKind != JsonValueKind.Object) continue;
            var name = ReadString(group, "name") ?? ReadString(group, "description") ?? ReadString(group, "id") ?? "Antigravity";
            var id = ReadString(group, "id") ?? "";
            var isGemini = name.Contains("gemini", StringComparison.OrdinalIgnoreCase)
                || id.Contains("gemini", StringComparison.OrdinalIgnoreCase);

            if (!group.TryGetProperty("buckets", out var bucketsElement) || bucketsElement.ValueKind != JsonValueKind.Array) continue;
            var buckets = new List<(int Order, string Text, string Detail)>();
            foreach (var bucket in bucketsElement.EnumerateArray())
            {
                if (bucket.ValueKind != JsonValueKind.Object) continue;
                if (bucket.TryGetProperty("disabled", out var disabled) && disabled.ValueKind == JsonValueKind.True) continue;
                if (!TryReadFraction(bucket, out var fraction)) continue;
                var percent = Math.Clamp(fraction * 100d, 0d, 100d);
                var windowId = ReadString(bucket, "window") ?? ReadString(bucket, "id") ?? "";
                var (order, label) = ClassifyWindow(windowId);
                var text = $"{label} {percent:0.#}%";
                var reset = "";
                var resetRaw = ReadString(bucket, "reset_time") ?? ReadString(bucket, "resetTime");
                if (!string.IsNullOrWhiteSpace(resetRaw)
                    && DateTimeOffset.TryParse(resetRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var resetAt)
                    && resetAt.Year >= 2000)
                {
                    reset = $"，{resetAt.ToLocalTime():M/d HH:mm} 重置";
                }
                buckets.Add((order, text, $"{text} 剩余{reset}"));
            }
            if (buckets.Count > 0)
                parsedGroups.Add((name, isGemini, buckets.OrderBy(b => b.Order).ToList()));
        }

        if (parsedGroups.Count == 0)
            return new(UnavailableText, "当前账户未提供 Antigravity 额度窗口");

        var primary = parsedGroups.FirstOrDefault(g => g.IsGemini);
        if (primary.Buckets == null) primary = parsedGroups[0];

        var chipText = "AGY  " + string.Join(" · ", primary.Buckets.Select(b => b.Text));
        var detailLines = new List<string>();
        foreach (var group in parsedGroups)
        {
            if (parsedGroups.Count > 1) detailLines.Add(group.Name);
            foreach (var bucket in group.Buckets)
                detailLines.Add(parsedGroups.Count > 1 ? $"  {bucket.Detail}" : bucket.Detail);
        }
        return new(chipText, string.Join("\n", detailLines));
    }

    private static bool HasErrorStatus(JsonElement obj) =>
        obj.TryGetProperty("status", out var status)
        && status.ValueKind == JsonValueKind.String
        && string.Equals(status.GetString(), "ERROR", StringComparison.OrdinalIgnoreCase);

    private static bool TryFindGroups(JsonElement root, out JsonElement groups)
    {
        if (root.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.Object
            && command.TryGetProperty("data", out var commandData) && commandData.ValueKind == JsonValueKind.Object
            && commandData.TryGetProperty("groups", out groups))
            return true;
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("groups", out groups))
            return true;
        if (root.TryGetProperty("groups", out groups))
            return true;
        groups = default;
        return false;
    }

    private static bool TryReadFraction(JsonElement bucket, out double fraction)
    {
        if ((bucket.TryGetProperty("remaining_fraction", out var prop) || bucket.TryGetProperty("remainingFraction", out prop))
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetDouble(out fraction)
            && double.IsFinite(fraction))
            return true;
        fraction = 0;
        return false;
    }

    private static string? ReadString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    private static (int Order, string Label) ClassifyWindow(string window)
    {
        if (window.Contains("FIVE_HOUR", StringComparison.OrdinalIgnoreCase)
            || window.Contains("5_HOUR", StringComparison.OrdinalIgnoreCase)
            || window.Contains("5H", StringComparison.OrdinalIgnoreCase)
            || window.Contains("SESSION", StringComparison.OrdinalIgnoreCase))
            return (300, "5小时");
        if (window.Contains("DAY", StringComparison.OrdinalIgnoreCase)
            || window.Contains("DAILY", StringComparison.OrdinalIgnoreCase)
            || window.Contains("24H", StringComparison.OrdinalIgnoreCase))
            return (1440, "今日");
        if (window.Contains("WEEK", StringComparison.OrdinalIgnoreCase)
            || window.Contains("7D", StringComparison.OrdinalIgnoreCase))
            return (10080, "本周");
        if (window.Contains("MONTH", StringComparison.OrdinalIgnoreCase))
            return (43200, "本月");
        return (99999, "额度");
    }

    private static Process CreateProcess(string executable, string arguments)
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo(executable, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetTempPath()
            }
        };
        CodexProcessNetwork.Apply(process.StartInfo);
        return process;
    }

    private static void KillQuietly(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch
        {
            try { if (!process.HasExited) process.Kill(); }
            catch { }
        }
    }
}
