// SPDX-License-Identifier: GPL-3.0-only
// Copyright (c) 2026 LumaDesk contributors

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LumaDesk;

public partial class MainWindow
{
    private readonly NightDimming nightDimming = new();
    private bool nightDimmingRetry;

    internal void UpdateNightDimming(DateTime now, bool force = false, Action<DisplayInfo, double>? applyOverlay = null)
    {
        bool changed = nightDimming.Update(Preferences, now);
        if (changed || (force && nightDimming.IsActive) || nightDimmingRetry)
            RefreshNightDimmingOverlays(applyOverlay);
    }

    private void RefreshNightDimmingOverlays(Action<DisplayInfo, double>? applyOverlay = null)
    {
        nightDimmingRetry = false;
        foreach (var display in Displays)
        {
            try { (applyOverlay ?? ApplyDimmingOverlay)(display, EffectiveOverlayDimming(display.Dimming)); }
            catch (Exception ex) { nightDimmingRetry = true; Status(ex.Message, true); }
        }
    }

    internal void SuspendNightDimming(DateTime now, Action<DisplayInfo, double>? applyOverlay = null)
    {
        bool wasActive = nightDimming.IsActive;
        nightDimming.Update(Preferences, now);
        bool active = nightDimming.IsActive;
        nightDimming.Suspend();
        if (wasActive || active || nightDimmingRetry) RefreshNightDimmingOverlays(applyOverlay);
    }

    internal UIElement CreateNightDimmingOptions()
    {
        var content = new StackPanel();
        var enabled = Toggle(Preferences.ExperimentalNightDimming, value =>
        {
            Preferences.ExperimentalNightDimming = value; Save(); UpdateNightDimming(DateTime.Now);
        });
        AutomationProperties.SetAutomationId(enabled, "night-dimming-enabled");
        AutomationProperties.SetName(enabled, L.T("night.title"));
        var labels = Ui.Labels(L.T("night.title"), L.T("night.help"));
        foreach (var label in labels.Children.OfType<TextBlock>()) label.TextWrapping = TextWrapping.Wrap;
        content.Children.Add(Ui.Row(labels, enabled));
        var start = new TextBox { Text = Preferences.NightDimmingStart, Width = 65, MaxLength = 5 };
        var end = new TextBox { Text = Preferences.NightDimmingEnd, Width = 65, MaxLength = 5 };
        AutomationProperties.SetAutomationId(start, "night-dimming-start");
        AutomationProperties.SetName(start, L.T("night.start"));
        AutomationProperties.SetAutomationId(end, "night-dimming-end");
        AutomationProperties.SetName(end, L.T("night.end"));
        content.Children.Add(Ui.Line());
        content.Children.Add(Ui.Row(Ui.Text(L.T("night.start")), start));
        content.Children.Add(Ui.Row(Ui.Text(L.T("night.end")), end));
        content.Children.Add(Ui.Line());

        var activeDays = new Dictionary<DayOfWeek, CheckBox>();
        var choices = new WrapPanel();
        var weekdays = CultureInfo.CurrentUICulture.DateTimeFormat;
        for (int i = 1; i <= 7; i++)
        {
            var day = (DayOfWeek)(i % 7);
            var choice = new CheckBox
            {
                Content = weekdays.GetAbbreviatedDayName(day),
                IsChecked = Preferences.NightDimmingDays?.Contains(day) == true,
                Margin = new Thickness(0, 6, 14, 6)
            };
            AutomationProperties.SetAutomationId(choice, "night-dimming-day-" + day);
            AutomationProperties.SetName(choice, weekdays.GetDayName(day));
            activeDays.Add(day, choice);
            choices.Children.Add(choice);
        }
        var shortcuts = new WrapPanel();
        void DayPreset(string key, Func<DayOfWeek, bool> include)
        {
            var button = Ui.Button(L.T("night." + key), () =>
            {
                foreach (var (day, choice) in activeDays) choice.IsChecked = include(day);
            });
            AutomationProperties.SetAutomationId(button, "night-dimming-" + key);
            button.Margin = new Thickness(0, 6, 6, 0);
            shortcuts.Children.Add(button);
        }
        DayPreset("daily", _ => true);
        DayPreset("weekdays", day => day is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
        DayPreset("weekend", day => day is DayOfWeek.Saturday or DayOfWeek.Sunday);
        content.Children.Add(Ui.Text(L.T("night.days")));
        content.Children.Add(choices);
        content.Children.Add(shortcuts);
        content.Children.Add(Ui.Line());

        var level = new Slider
        {
            Minimum = 1, Maximum = BrightnessRules.MaxDimming, TickFrequency = 1,
            IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 5,
            Value = NightDimming.ValidMinimum(Preferences.NightDimmingPercent) ? Preferences.NightDimmingPercent : 35,
            Margin = new Thickness(0, 4, 0, 4)
        };
        AutomationProperties.SetAutomationId(level, "night-dimming-percent");
        AutomationProperties.SetName(level, L.T("night.strength"));
        var percent = Ui.Text("");
        content.Children.Add(Ui.Row(Ui.Text(L.T("night.strength")), percent));
        content.Children.Add(level);

        List<DayOfWeek> SelectedDays() => activeDays.Where(pair => pair.Value.IsChecked == true)
            .Select(pair => pair.Key).ToList();
        int Strength() => (int)Math.Round(level.Value);
        var preview = Ui.Text("", 12, "#626B78");
        preview.TextWrapping = TextWrapping.Wrap;
        preview.Margin = new Thickness(0, 8, 0, 10);
        AutomationProperties.SetAutomationId(preview, "night-dimming-preview");
        content.Children.Add(preview);
        var save = Ui.Button(L.T("night.apply"), () =>
        {
            var selected = SelectedDays();
            if (!NightDimming.ValidWindow(start.Text, end.Text)) { Status(L.T("night.invalid"), true); return; }
            if (!NightDimming.ValidDays(selected)) { Status(L.T("night.noDays"), true); return; }
            Preferences.NightDimmingStart = start.Text;
            Preferences.NightDimmingEnd = end.Text;
            Preferences.NightDimmingDays = selected;
            Preferences.NightDimmingPercent = Strength();
            Status(L.T("night.applied"));
            Save();
            UpdateNightDimming(DateTime.Now);
        });
        AutomationProperties.SetAutomationId(save, "night-dimming-apply");
        content.Children.Add(save);

        void Preview()
        {
            percent.Text = Strength() + "%";
            var selected = SelectedDays();
            var window = NightDimming.CurrentOrNext(start.Text, end.Text, selected, DateTime.Now);
            save.IsEnabled = window.HasValue;
            preview.Text = window.HasValue
                ? L.F("night.preview", window.Value.Start.ToString("ddd MM/dd HH:mm", CultureInfo.CurrentUICulture),
                    window.Value.End.ToString("ddd MM/dd HH:mm", CultureInfo.CurrentUICulture), Strength())
                : L.T(selected.Count == 0 ? "night.noDays" : "night.invalid");
        }
        start.TextChanged += (_, _) => Preview();
        end.TextChanged += (_, _) => Preview();
        level.ValueChanged += (_, _) => Preview();
        foreach (var choice in activeDays.Values)
        {
            choice.Checked += (_, _) => Preview();
            choice.Unchecked += (_, _) => Preview();
        }
        Preview();
        return Ui.Card(content);
    }
}
