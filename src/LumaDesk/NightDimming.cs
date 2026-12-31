// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 LumaDesk contributors

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LumaDesk;

// Wall-clock presentation state, separate from saved/manual brightness. No hardware writes.
internal sealed class NightDimming
{
    private (DateTime Start, DateTime End)? occurrence, suspended;
    private int minimum;
    internal bool IsActive { get; private set; }

    internal static bool ValidWindow(string? start, string? end) =>
        Parse(start, out var from) && Parse(end, out var to) && from != to;

    private static bool Parse(string? value, out TimeSpan time) =>
        TimeSpan.TryParseExact(value, @"hh\:mm", CultureInfo.InvariantCulture, out time);

    internal static bool ValidDays(IReadOnlyCollection<DayOfWeek>? days) =>
        days is { Count: >= 1 and <= 7 } && days.All(day => Enum.IsDefined(day)) &&
        days.Distinct().Count() == days.Count;

    internal static bool ValidMinimum(int value) => value is >= 1 and <= BrightnessRules.MaxDimming;

    // An overnight window belongs to its start day. Look back one day for the
    // current occurrence, and ahead one full week for the next selected start.
    // Both preview and application use local wall time without replaying missed days.
    internal static (DateTime Start, DateTime End)? CurrentOrNext(string? start, string? end,
        IReadOnlyCollection<DayOfWeek>? days, DateTime now)
    {
        if (!Parse(start, out var from) || !Parse(end, out var to) || from == to || !ValidDays(days))
            return null;
        for (int offset = from > to ? -1 : 0; offset <= 7; offset++)
        {
            long ticks = now.Date.Ticks + offset * TimeSpan.TicksPerDay;
            if (ticks < 0 || ticks > DateTime.MaxValue.Ticks) continue;
            var day = new DateTime(ticks, now.Kind);
            if (!days!.Contains(day.DayOfWeek)) continue;
            if (from > to && day == DateTime.MaxValue.Date) continue;
            var finish = from > to ? day.AddDays(1) + to : day + to;
            if (now < finish) return (day + from, finish);
        }
        return null;
    }

    internal bool Update(Preferences preferences, DateTime now) =>
        Update(preferences.ExperimentalNightDimming, preferences.NightDimmingStart,
            preferences.NightDimmingEnd, now, preferences.NightDimmingDays, preferences.NightDimmingPercent);

    internal bool Update(bool enabled, string? start, string? end, DateTime now,
        IReadOnlyCollection<DayOfWeek>? days, int percent)
    {
        bool previous = IsActive;
        int previousMinimum = minimum;
        var window = enabled && ValidMinimum(percent) ? CurrentOrNext(start, end, days, now) : null;
        if (!window.HasValue) suspended = null;
        occurrence = window.HasValue && now >= window.Value.Start ? window : null;
        minimum = percent;
        IsActive = occurrence.HasValue && occurrence != suspended;
        return previous != IsActive || (IsActive && previousMinimum != minimum);
    }

    internal void Suspend()
    {
        suspended = occurrence;
        IsActive = false;
    }

    // Keep stronger manual shading and never alter the baseline recorded in presets.
    internal double EffectiveDimming(double baseline) => IsActive ? Math.Max(baseline, minimum) : baseline;
}
