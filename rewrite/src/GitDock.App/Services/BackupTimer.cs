using Avalonia.Threading;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Services;

/// <summary>
/// The automatic backup (BAK-02; ps:4491). Once a minute it asks <see cref="BackupSchedule"/> whether a run is due and,
/// while the app is idle and someone is signed in, backs up every project. The time is noted BEFORE the run, so a
/// failing run is not retried every minute.
/// </summary>
public sealed class BackupTimer
{
    private readonly IShellHost _host;
    private readonly BackupSchedule _schedule;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private bool _running;

    public BackupTimer(IShellHost host) : this(host, BackupSchedule.Default()) { }

    public BackupTimer(IShellHost host, BackupSchedule schedule)
    {
        _host = host;
        _schedule = schedule;
        _timer.Tick += async (_, _) => await TickAsync();
    }

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();

    private async Task TickAsync()
    {
        if (_running || _host.IsBusy || _host.Login is not { } login) return;
        if (!BackupSchedule.IsDue(_schedule.Load(), DateTime.Now)) return;
        _running = true;
        try
        {
            _schedule.MarkRun(DateTime.Now);
            _host.AddLog("Automatic backup starting...");
            var (gh, git, projects) = (_host.Gh, _host.Git, _host.Projects.ToList());
            await _host.RunCancellableJobAsync("Automatic backup",
                ct => BackupRunner.BackupAll(gh, git, login, projects, "automatic", ct));
        }
        finally { _running = false; }
    }
}
