// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Linq;
using Microsoft.UI.Xaml;
using PigeonPost.Models;

namespace PigeonPost.Services;

/// <summary>
/// Checks the configured keep-awake schedule every minute and calls
/// <see cref="KeepAwakeService.Ping"/> when inside a scheduled window or
/// <see cref="KeepAwakeService.Disable"/> when outside all windows.
/// </summary>
public sealed class ScheduledKeepAwakeService : IDisposable
{
    private readonly KeepAwakeService _keepAwake;
    private readonly DispatcherTimer  _timer;
    private bool _wasActive;

    public ScheduledKeepAwakeService(KeepAwakeService keepAwake)
    {
        _keepAwake = keepAwake;
        _timer     = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += (_, _) => Evaluate();
    }

    public void Start()
    {
        Evaluate(); // immediate first check
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public void Dispose() => _timer.Stop();

    /// <summary>Forces the service to re-read the schedule from settings immediately.</summary>
    public void UpdateSchedule(System.Collections.Generic.List<KeepAwakeScheduleEntry>? _)
        => Evaluate();

    private void Evaluate()
    {
        var schedule = SettingsService.Current.KeepAwakeSchedule;
        if (schedule.Count == 0) return;

        var now  = DateTime.Now;
        var time = TimeOnly.FromDateTime(now);
        var day  = now.DayOfWeek;

        var inWindow = schedule.Any(e =>
            e.Days.Contains(day) &&
            time >= e.Start &&
            time < e.End);

        if (inWindow && !_wasActive)
        {
            _keepAwake.Ping();
            _wasActive = true;
        }
        else if (!inWindow && _wasActive)
        {
            _keepAwake.Disable();
            _wasActive = false;
        }
    }
}
