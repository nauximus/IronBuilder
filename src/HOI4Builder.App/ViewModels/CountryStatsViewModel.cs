using System;
using System.Globalization;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public sealed class CountryStatsViewModel : CountryTabViewModel
{
    public CountryStatsViewModel(Country country, UndoStack history) : base(country, history)
    {    
    }

    public string Stability
    {
        get => FormatPercent(Country.Stability);
        set
        {
            EditPercent("stability", value, () => Country.Stability, x => Country.Stability = x);
            OnPropertyChanged();    // also restores or normalizes the text
        }
    }

    public string WarSupport
    {
        get => FormatPercent(Country.WarSupport);
        set
        {
            EditPercent("war support", value, () => Country.WarSupport, x => Country.WarSupport = x);
            OnPropertyChanged();
        }
    }

    public string ResearchSlots
    {
        get => Country.ResearchSlots.ToString(CultureInfo.InvariantCulture);
        set
        {
            EditCount("research slots", value, () => Country.ResearchSlots, x => Country.ResearchSlots = x);
            OnPropertyChanged();
        }
    }

    public string Convoys
    {
        get => Country.Convoys.ToString(CultureInfo.InvariantCulture);
        set
        {
            EditCount("convoys", value, () => Country.Convoys, x => Country.Convoys = x);
            OnPropertyChanged();
        }
    }

    private static string FormatPercent(double value)
        => value.ToString("0.##", CultureInfo.InvariantCulture);
    
    private void EditPercent(string label, string? text, Func<double> get, Action<double> set)
    {
        var s = (text ?? "").Trim().Replace(',', '.');

        // written as !(in range) so that NaN is rejected too
        if (!double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
            || !(v >= 0 && v <= 100))
        {
            Error = $"The {label} must be a number from 0 to 100.";
            return;
        }

        Apply($"Set {label} of {Country.Tag}", get, set, v);
    }

    private void EditCount(string label, string? text, Func<int> get, Action<int> set)
    {
        var s = (text ?? "").Trim();

        if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var v))
        {
            Error = $"The {label} must be a whole number, 0 or more";
            return;
        }

        Apply($"Set {label} of {Country.Tag}", get, set, v);
    }


}