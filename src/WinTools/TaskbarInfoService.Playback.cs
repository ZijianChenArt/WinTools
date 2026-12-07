using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinTools.Services;

namespace WinTools;

internal sealed partial class TaskbarInfoService
{
    private const int PlayingId = 8;
    private bool _showQuota, _showPlayback, _readingPlayback, _playbackErrorLogged;
    private long _nextPlaybackSample;
    private int _playbackRevision;
    private float _playbackStart;
    private readonly Dictionary<string, long> _lastAudio = new(StringComparer.OrdinalIgnoreCase);
    private string[] _playingApps = [];

    private string PlaybackLabel(int layoutLevel)
    {
        if (!_showPlayback || _quotaSource?._playingApps is not { Length: > 0 } apps) return "";
        return layoutLevel >= 2 ? $"♫ {apps.Length}" :
            apps.Length == 1 ? $"♫ {apps[0]}" : $"♫ {apps[0]} +{apps.Length - 1}";
    }

    private async Task PollPlaybackAsync()
    {
        var now = Environment.TickCount64;
        if (_readingPlayback || now < _nextPlaybackSample) return;
        _nextPlaybackSample = now + 500;
        _readingPlayback = true;
        var revision = _playbackRevision;
        string[] names = [];
        try { names = await Task.Run(AudioDeviceService.ReadPlayingApplications); }
        catch (Exception ex)
        {
            if (!_playbackErrorLogged) ErrorReporter.Log("TaskbarInfo.Playback", ex);
            _playbackErrorLogged = true;
        }
        finally { _readingPlayback = false; }
        if (_disposed || !_showPlayback || revision != _playbackRevision) return;

        now = Environment.TickCount64;
        foreach (var name in names) _lastAudio[name] = now;
        foreach (var expired in _lastAudio.Where(pair => now - pair.Value > 1800).Select(pair => pair.Key).ToArray())
            _lastAudio.Remove(expired);
        // Preserve the first shown name while it is still playing, so the bar doesn't shift with every peak.
        var current = _playingApps.Where(_lastAudio.ContainsKey)
            .Concat(_lastAudio.Keys.Except(_playingApps, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (current.SequenceEqual(_playingApps)) return;
        _playingApps = current;
        _quotaOverlay?._audioPicker?.UpdatePlayback(current);
        SafeTick();
    }

    private void ResetPlayback()
    {
        _playbackRevision++;
        _lastAudio.Clear();
        _playingApps = [];
        _nextPlaybackSample = 0;
    }

    private void ShowPlayback()
    {
        if (_disposed || !_showPlayback || _quotaSource is not { } source ||
            !_visible || _bounds is not { } bounds || _layout.Playback <= 0) return;
        try
        {
            _audioPicker ??= new AudioDevicePickerWindow();
            if (_audioPicker.IsOpen) { _audioPicker.HidePicker(); return; }
            _audioPicker.IsToggleButtonAt = (x, y) => _visible && _bounds is { } rect &&
                y >= rect.Y && y < rect.Y + rect.Height && HitAt(x - rect.X) == PlayingId;
            _audioPicker.ShowAt(bounds.X + (int)_playbackStart, bounds.Y, source._playingApps);
        }
        catch (Exception ex) { ErrorReporter.Log("TaskbarInfo.PlaybackPopup", ex); }
    }
}
