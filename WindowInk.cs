using System.Runtime.InteropServices;
using System.Windows;

namespace Scribo;

// Live window identifiers stay in memory. Never use a saved HWND to identify a
// window in a later session, when Windows may have recycled it for another app.
internal readonly record struct WindowIdentity(nint Handle, uint Process, uint Thread)
{
    internal static WindowIdentity? Foreground() => Read(GetForegroundWindow());

    internal static WindowIdentity? Read(nint handle)
    {
        if (handle == 0) return null;
        uint thread = GetWindowThreadProcessId(handle, out uint process);
        return thread == 0 || process == 0 ? null : new WindowIdentity(handle, process, thread);
    }

    internal bool IsScribo => Process == Environment.ProcessId;
    internal bool IsAlive => Read(Handle) == this;
    internal Point? Position => !IsIconic(Handle) && GetWindowRect(Handle, out var rect)
        ? new Point(rect.Left, rect.Top) : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint handle, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint handle, out WindowRect rect);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint handle);
}

internal sealed class WindowLinks
{
    private readonly Dictionary<WindowIdentity, Guid> _links = [];
    internal bool Any => _links.Count != 0;
    internal bool IsLinked(Guid id) => _links.ContainsValue(id);
    internal Guid? Find(WindowIdentity window) => _links.TryGetValue(window, out var id) ? id : null;

    internal void Link(Guid id, WindowIdentity window)
    {
        Unlink(id);
        _links[window] = id;
    }

    internal void Unlink(Guid id)
    {
        foreach (var pair in _links.Where(pair => pair.Value == id).ToArray()) _links.Remove(pair.Key);
    }

    internal void ForgetClosed()
    {
        foreach (var window in _links.Keys.Where(w => !w.IsAlive).ToArray()) _links.Remove(window);
    }
}

public partial class OverlayWindow
{
    internal Guid? WindowId => _document.SelectedWindow;
    internal string? SheetName => _document.WindowName;
    internal IEnumerable<(Guid Id, string Name)> WindowNames => _document.WindowNames;
    internal Guid AddWindowSheet(string name) => _document.AddWindow(name);

    internal void RemoveWindowSheet(Guid id)
    {
        CommitActiveText();
        _document.RemoveWindow(id);
        DisplayPage();
        DocumentChanged?.Invoke();
    }

    internal void SelectWindowSheet(Guid? id, BoardView? origin = null)
    {
        if (CurrentBoardMode != BoardMode.Transparent || (WindowId == id && (origin == null || View == origin))) return;
        bool changed = id != WindowId;
        CommitActiveText();
        if (!_document.SelectWindow(id, origin)) return;
        DisplayPage();
        if (changed) ShowViewHint(SheetName == null ? "Desktop ink" : $"Window ink   ·   {SheetName}");
        DocumentChanged?.Invoke();
    }
}
