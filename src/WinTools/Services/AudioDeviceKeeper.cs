using System;
using System.Threading;

namespace WinTools.Services;

/// <summary>
/// 把默认扬声器 / 麦克风维持在用户在音频设备弹窗里选过的设备上。
/// 优先通过 Core Audio <c>IMMNotificationClient</c> 事件监听设备与默认端点变化，
/// 启动后校准一次，空闲零轮询；仅在注册监听失败时回退到 5 秒定时检查。
/// </summary>
internal static class AudioDeviceKeeper
{
    private static readonly object Gate = new();
    private static IDisposable? _subscription;
    private static Timer? _timer;
    private static bool _started;
    private static bool _fallbackPolling;
    private static int _running;
    private static string _lastLogged = "";

    internal static void Start()
    {
        lock (Gate)
        {
            if (_started) return;
            _started = true;
            try
            {
                _subscription = AudioDeviceService.SubscribeEndpointChanges(ScheduleCheck);
                _fallbackPolling = false;
                // 启动后校准一次，之后仅由 Core Audio 事件触发。
                _timer = new Timer(_ => Check(), null, TimeSpan.FromSeconds(8), Timeout.InfiniteTimeSpan);
            }
            catch (Exception ex)
            {
                ErrorReporter.Log("AudioKeeper.SubscribeFallback", ex);
                _fallbackPolling = true;
                _timer = new Timer(_ => Check(), null, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(5));
            }
        }
    }

    internal static void Stop()
    {
        IDisposable? subscription;
        Timer? timer;
        lock (Gate)
        {
            if (!_started) return;
            _started = false;
            _fallbackPolling = false;
            subscription = _subscription;
            _subscription = null;
            timer = _timer;
            _timer = null;
        }
        try { subscription?.Dispose(); }
        catch (Exception ex) { ErrorReporter.Log("AudioKeeper.Stop", ex); }
        timer?.Dispose();
    }

    private static void ScheduleCheck()
    {
        lock (Gate)
        {
            if (!_started || _fallbackPolling || _timer == null) return;
            // 350ms 防抖：插拔耳机或切默认设备时系统常连续发出多条角色变更通知。
            try { _timer.Change(TimeSpan.FromMilliseconds(350), Timeout.InfiniteTimeSpan); }
            catch (ObjectDisposedException) { }
        }
    }

    private static void Check()
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        try
        {
            var config = SettingsService.Instance.Current;
            // 「记住所选设备」恒开启，没有开关。
            for (var flow = 0; flow < 2; flow++)
            {
                var id = flow == 0 ? config.AudioPreferredOutputId : config.AudioPreferredInputId;
                var target = AudioDeviceService.FindPreferredDeviceToRestore(flow, id);
                if (target == null || id != (flow == 0 ? config.AudioPreferredOutputId : config.AudioPreferredInputId)) continue;
                AudioDeviceService.Select(target);
                var message = $"{(flow == 0 ? "扬声器" : "麦克风")}被系统改动，已切回「{target.Name}」";
                if (message != _lastLogged) { _lastLogged = message; ErrorReporter.Log("AudioKeeper", message); }
            }
        }
        catch (Exception ex) { ErrorReporter.Log("AudioKeeper", ex); }
        finally { Interlocked.Exchange(ref _running, 0); }
    }
}
