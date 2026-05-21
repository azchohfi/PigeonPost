// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Collections.Generic;

namespace PigeonPost.Models;

/// <summary>
/// A recurring time window during which PigeonPost automatically keeps the PC awake.
/// </summary>
public sealed class KeepAwakeScheduleEntry
{
    /// <summary>Days of week this window applies to. Empty = disabled.</summary>
    public List<DayOfWeek> Days { get; set; } = [];

    /// <summary>Start time (local clock, 24-hour).</summary>
    public TimeOnly Start { get; set; } = new(9, 0);

    /// <summary>End time (local clock, 24-hour).</summary>
    public TimeOnly End { get; set; } = new(18, 0);
}
