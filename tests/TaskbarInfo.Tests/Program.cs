using System;
using System.Text.Json;
using System.Threading;
using WinTools.Services;

static void Check(string json, string expected)
{
    using var doc = JsonDocument.Parse(json);
    var actual = CodexQuotaReader.Parse(doc.RootElement).Text;
    if (actual != expected) throw new Exception($"Expected {expected}; got {actual}");
}
Check("""{"rateLimits":{"primary":{"usedPercent":25,"windowDurationMins":300},"secondary":{"usedPercent":60,"windowDurationMins":10080}}}""", "Codex  5小时 75% · 本周 40%");
Check("""{"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":100,"windowDurationMins":10080}}},"rateLimits":{"primary":{"usedPercent":0,"windowDurationMins":300}}}""", "Codex  本周 0%");
Check("""{"rateLimits":{"primary":null,"secondary":null}}""", "Codex 额度暂不可用");
Check("""{"rateLimits":{"primary":{"usedPercent":null,"windowDurationMins":300}}}""", "Codex 额度暂不可用");
Check("""{"rateLimits":{"primary":{"usedPercent":-5,"windowDurationMins":60},"secondary":{"usedPercent":150,"windowDurationMins":15}}}""", "Codex  15分钟 0% · 1小时 100%");
Check("""{"rateLimits":{"limitId":"other","primary":{"usedPercent":20}}}""", "Codex 额度暂不可用");
Check("""{"rateLimitsByLimitId":{"other":{"primary":{"usedPercent":20}}}}""", "Codex 额度暂不可用");
Console.WriteLine("7 quota parsing checks passed.");
void CheckClaude(string json, string expected)
{
    using var doc = JsonDocument.Parse(json);
    var actual = ClaudeOAuthProtocol.ParseUsage(doc.RootElement).Text;
    if (actual != expected) throw new Exception($"Expected {expected}; got {actual}");
}
CheckClaude("""{"five_hour":{"utilization":25,"resets_at":"2099-01-01T00:00:00Z"},"seven_day":{"utilization":60,"resets_at":null}}""", "Claude  5小时 75% · 本周 40%");
CheckClaude("""{"limits":[{"kind":"session","percent":30},{"kind":"weekly_all","percent":70},{"kind":"weekly_scoped","percent":100}]}""", "Claude  5小时 70% · 本周 30%");
CheckClaude("""{"five_hour":{"utilization":25,"resets_at":"2020-01-01T00:00:00Z"}}""", "Claude 额度暂不可用");
CheckClaude("""{"context_window":{"remaining_percentage":90}}""", "Claude 额度暂不可用");
CheckClaude("""{"five_hour":{"utilization":null},"seven_day":null}""", "Claude 额度暂不可用");
CheckClaude("""{"five_hour":{"utilization":-5},"seven_day":{"utilization":120}}""", "Claude  5小时 100% · 本周 0%");
var flow = new ClaudeOAuthProtocol();
var exchange = flow.ExchangeForm("code+test#" + flow.State);
if (exchange["code"] != "code+test" || exchange["code_verifier"].Length < 43 || !flow.AuthorizationUrl.StartsWith("https://claude.com/cai/oauth/authorize?")) throw new Exception("Invalid PKCE flow");
var expectedChallenge = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(exchange["code_verifier"]))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
if (!flow.AuthorizationUrl.Contains("code_challenge=" + expectedChallenge)) throw new Exception("PKCE challenge mismatch");
foreach (var invalid in new[] { "code", "code#wrong-state", "#" + flow.State, "code#" + flow.State + "#extra" })
{
    bool rejected = false;
    try { flow.ExchangeForm(invalid); } catch (InvalidOperationException) { rejected = true; }
    if (!rejected) throw new Exception("Invalid callback accepted");
}
Console.WriteLine("Claude quota parsing, PKCE challenge and callback state checks passed.");
void CheckAntigravity(string json, string expected)
{
    using var doc = JsonDocument.Parse(json);
    var actual = AntigravityQuotaReader.Parse(doc.RootElement).Text;
    if (actual != expected) throw new Exception($"Expected {expected}; got {actual}");
}
CheckAntigravity("""{"status":"SUCCESS","command":{"data":{"groups":[{"name":"Gemini Models","buckets":[{"window":"WEEKLY","remaining_fraction":0.38699,"reset_time":"2026-12-28T00:00:00Z"},{"window":"FIVE_HOUR","remaining_fraction":0.85,"reset_time":"2026-12-22T12:00:00Z"}]},{"name":"Claude and GPT models","buckets":[{"window":"WEEKLY","remaining_fraction":0.99,"reset_time":"2026-12-28T00:00:00Z"}]}]}}}""", "AGY  5小时 85% · 本周 38.7%");
CheckAntigravity("""{"command":{"data":{"groups":[{"id":"partner","description":"Partner Pool","buckets":[{"id":"7d_limit","remainingFraction":1.0,"resetTime":"1970-01-01T00:00:00Z"}]}]}}}""", "AGY  本周 100%");
CheckAntigravity("""{"command":{"data":{"groups":[]}}}""", "AGY 额度暂不可用");
CheckAntigravity("""{"command":{"data":{"groups":[{"name":"Gemini Models","buckets":[{"window":"FIVE_HOUR","remaining_fraction":-0.1},{"window":"WEEKLY","remaining_fraction":1.5}]}]}}}""", "AGY  5小时 0% · 本周 100%");
{
    var multi = AntigravityQuotaReader.ParseOutput("info line\n{\"command\":{\"data\":{\"groups\":[{\"name\":\"Gemini Models\",\"buckets\":[{\"window\":\"5h\",\"remaining_fraction\":0.44584354758262634,\"reset_time\":\"1970-01-01T00:00:00Z\"}]},{\"name\":\"Claude and GPT models\",\"buckets\":[{\"window\":\"weekly\",\"remaining_fraction\":0},{\"window\":\"5h\",\"disabled\":true,\"remaining_fraction\":1}]}]}}}");
    if (multi.Text != "AGY  5小时 44.6%" || !multi.Detail.Contains("Gemini Models") || !multi.Detail.Contains("Claude and GPT models") || multi.Detail.Contains("1970") || multi.Detail.Contains("100%"))
        throw new Exception($"Unexpected Antigravity multi-group detail: {multi.Text} | {multi.Detail}");
}
{
    bool rejected = false;
    try { AntigravityQuotaReader.ParseOutput("""{"status":"ERROR","response":"Not supported"}"""); } catch (InvalidOperationException) { rejected = true; }
    if (!rejected) throw new Exception("ERROR status should throw");
}
Console.WriteLine("Antigravity quota parsing checks passed.");
if (Array.IndexOf(args, "--live") >= 0)
{
    var result = await CodexQuotaReader.ReadAsync(CancellationToken.None);
    Console.WriteLine(result.Text);
    Console.WriteLine(result.Detail);
}

if (CodexProcessNetwork.Parse("127.0.0.1:7897") != "http://127.0.0.1:7897"
    || CodexProcessNetwork.Parse("http=proxy-a:8080;https=proxy-b:8090") != "http://proxy-b:8090"
    || CodexProcessNetwork.Parse("http=proxy-a:8080") != null
    || CodexProcessNetwork.Parse("http://proxy:8080/path") != null
    || CodexProcessNetwork.Parse("http://user:password@proxy:8080") != null)
    throw new Exception("System proxy parsing failed");
Console.WriteLine("5 system-proxy parsing checks passed.");

// 不论偏左或居中，展开全程保持完整按钮条的中点，不读取鼠标坐标。
foreach (var dpi in new[] { 1f, 1.25f, 1.5f, 2f })
foreach (var expandedLeft in new[] { -1192, 8, 700 })
{
    var expandedWidth = (int)(163 * dpi);
    var fixedCenter = expandedLeft + expandedWidth / 2f;
    var previousScale = .75f;
    for (var ms = 0; ms <= 220; ms++)
    {
        var scale = TaskbarHoverMotion.ScaleAt(.75f, 1, ms);
        if (scale < previousScale || scale > 1) throw new Exception("Hover scale overshot or reversed");
        var width = (int)(expandedWidth * scale);
        var left = TaskbarHoverMotion.Left(expandedLeft, expandedWidth, width, -1200, 2000);
        if (Math.Abs(left + width / 2f - fixedCenter) > .51f) throw new Exception("Fixed expansion center moved");
        previousScale = scale;
    }
}
if (TaskbarHoverMotion.ScaleAt(.75f, 1, 0) != .75f || TaskbarHoverMotion.ScaleAt(.75f, 1, 220) != 1
    || TaskbarHoverMotion.ScaleAt(1, .75f, 220) != .75f
    || TaskbarHoverMotion.Left(700, 160, 160, 0, 2000) != 700
    || TaskbarHoverMotion.Left(-20, 160, 160, 0, 2000) != 0)
    throw new Exception("Hover endpoints, alignment restore or screen clamp failed");
var interrupted = TaskbarHoverMotion.ScaleAt(.75f, 1, 80);
if (TaskbarHoverMotion.ScaleAt(interrupted, .75f, 0) != interrupted)
    throw new Exception("Reversing hover motion jumped at its first frame");
Console.WriteLine("Fixed hover center, easing, interruption, alignment and screen-edge checks passed.");

// 悬浮独立于两种对齐：悬浮时额度仍按用户选择的位置显示，非悬浮时避开按钮。
foreach (var infoCentered in new[] { false, true })
foreach (var iconsCentered in new[] { false, true })
foreach (var floating in new[] { false, true })
{
    var preferred = TaskbarStripPlacement.QuotaPreferredLeft(0, 1200, 200, 8,
        infoCentered, floating, floating ? null : 300);
    var expected = floating ? (infoCentered ? 500 : 8) : 308;
    if (preferred != expected) throw new Exception("Independent floating/quota alignment policy failed");
    var blocked = iconsCentered
        ? new[] { (Left: 450, Right: 750), (Left: 1100, Right: 1200) }
        : new[] { (Left: 0, Right: 350), (Left: 1100, Right: 1200) };
    if (!TaskbarStripPlacement.TryFind(0, 1200, blocked, 200, preferred, 8, out var quotaX))
        throw new Exception("Expected safe taskbar quota slot");
    foreach (var block in blocked)
        if (quotaX < block.Right + 8 && quotaX + 200 > block.Left - 8)
            throw new Exception("Quota overlaps system icons");
}
if (!TaskbarStripPlacement.TryFind(-1200, 0, new[] { (Left: -750, Right: -450), (Left: -100, Right: 0) },
        200, -1192, 8, out var negativeX) || negativeX != -1192)
    throw new Exception("Negative-coordinate monitor layout failed");
if (!TaskbarStripPlacement.TryFind(0, 1200, new[] { (Left: 0, Right: 200), (Left: 150, Right: 350), (Left: 1100, Right: 1200) },
        200, 500, 8, out var mergedX) || mergedX != 500)
    throw new Exception("Overlapping system reservations lost a valid slot");
if (TaskbarStripPlacement.TryFind(0, 500, new[] { (Left: 0, Right: 500) }, 80, 8, 8, out _))
    throw new Exception("Quota must not cover icons when taskbar is full");
if (!TaskbarStripPlacement.TryFind(0, 900, new[] { (Left: 8, Right: 200), (Left: 700, Right: 900) },
        200, 208, 8, out var besideButtons) || besideButtons != 208)
    throw new Exception("Quota must reserve the in-taskbar buttons");
Console.WriteLine("Independent floating, taskbar alignment, icon/button avoidance, negative monitor and full-taskbar checks passed.");

// 拖动位置以完整尺寸的中心/底边保存，悬停缩放与显示器变化不应把它拉回任务栏中间。
foreach (var work in new[] { (Left: 0, Top: 0, Right: 1920, Bottom: 1040), (Left: -1920, Top: -1080, Right: 0, Bottom: 0) })
foreach (var requested in new[] { (X: int.MinValue, Y: int.MinValue), (X: 500, Y: 400), (X: int.MaxValue, Y: int.MaxValue) })
{
    var anchor = TaskbarFloatPlacement.ClampAnchor(requested.X, requested.Y, 201, 63,
        work.Left, work.Top, work.Right, work.Bottom);
    var expanded = TaskbarFloatPlacement.Position(anchor.CenterX, anchor.BottomY, 201, 63);
    if (expanded.X < work.Left || expanded.X + 201 > work.Right || expanded.Y < work.Top || expanded.Y + 63 > work.Bottom)
        throw new Exception("Expanded floating toolbar escaped the target monitor");
    var idle = TaskbarFloatPlacement.Position(anchor.CenterX, anchor.BottomY, 151, 47);
    if (Math.Abs((expanded.X + 201 / 2d) - (idle.X + 151 / 2d)) > .51 || expanded.Y + 63 != idle.Y + 47)
        throw new Exception("Dragged floating anchor moved during hover scaling");
}
var saved = TaskbarFloatPlacement.ClampAnchor(600, 500, 200, 60, 0, 0, 1920, 1040);
if (saved != (600, 500) || TaskbarFloatPlacement.Position(saved.CenterX, saved.BottomY, 200, 60) != (500, 440))
    throw new Exception("Valid custom floating position was reset");
Console.WriteLine("Floating anchor persistence, hover stability, screen edges and negative-monitor checks passed.");

if (!TaskbarStripPlacement.SameClusters(new[] { (0, 100), (400, 900) }, new[] { (0, 100), (400, 900) })
    || TaskbarStripPlacement.SameClusters(new[] { (0, 100) }, new[] { (0, 101) })
    || TaskbarStripPlacement.SameClusters(new[] { (0, 100) }, null)
    || TaskbarStripPlacement.NextScanIntervalSeconds(0) != 3
    || TaskbarStripPlacement.NextScanIntervalSeconds(1) != 6
    || TaskbarStripPlacement.NextScanIntervalSeconds(2) != 12
    || TaskbarStripPlacement.NextScanIntervalSeconds(3) != 20
    || TaskbarStripPlacement.NextScanIntervalSeconds(10) != 20)
    throw new Exception("Taskbar adaptive scan backoff check failed.");
Console.WriteLine("Taskbar adaptive UIA scan backoff checks passed.");
