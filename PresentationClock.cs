namespace Scribo;

internal sealed class PresentationClock
{
    private readonly TimeProvider _time;
    private long _started;
    private TimeSpan _remaining, _break;
    private bool _inBreak;

    internal PresentationClock(TimeProvider? time = null) => _time = time ?? TimeProvider.System;
    internal bool Active { get; private set; }
    internal bool Running { get; private set; }
    internal bool Finished { get; private set; }
    private TimeSpan Remaining => Running ? _remaining - _time.GetElapsedTime(_started) : _remaining;

    internal string Message
    {
        get
        {
            if (!Active) return "";
            if (Finished) return _inBreak ? "Break over" : "Time’s up";
            int seconds = (int)Math.Max(0, Math.Ceiling(Remaining.TotalSeconds));
            string label = !Running ? "Paused" : _inBreak ? "Break" : "Talk";
            return $"{label}   {seconds / 60:D2}:{seconds % 60:D2}";
        }
    }

    internal void Start(TimeSpan duration, TimeSpan rest)
    {
        _remaining = duration;
        _break = rest;
        _started = _time.GetTimestamp();
        _inBreak = Finished = false;
        Active = Running = true;
    }

    internal bool Update()
    {
        if (!Running || Remaining > TimeSpan.Zero) return false;
        if (!_inBreak && _break > TimeSpan.Zero)
        {
            _inBreak = true;
            _remaining += _break;
            if (Remaining > TimeSpan.Zero) return true;
        }
        Running = false;
        Finished = true;
        return true;
    }

    internal void TogglePause()
    {
        Update();
        if (!Active || Finished) return;
        _remaining = Remaining;
        _started = _time.GetTimestamp();
        Running = !Running;
    }

    internal void Stop() => Active = Running = Finished = false;
}
