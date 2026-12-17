using CommunityToolkit.Mvvm.ComponentModel;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// The APP page's UNITS tab: which unit lengths are printed in on the tablet's basics and mapping tabs. Two bools,
/// one for each radio button, over the one saved value.
/// </summary>
public sealed class UnitsViewModel : ObservableObject
{
    public bool UnitsMetric
    {
        get => UnitsSettings.Current == MeasurementUnits.Metric;
        set { if (value) SetUnits(MeasurementUnits.Metric); }
    }

    public bool UnitsImperial
    {
        get => UnitsSettings.Current == MeasurementUnits.Imperial;
        set { if (value) SetUnits(MeasurementUnits.Imperial); }
    }

    private void SetUnits(MeasurementUnits units)
    {
        if (UnitsSettings.Current == units) return;
        UnitsSettings.Set(units);
        OnPropertyChanged(nameof(UnitsMetric));
        OnPropertyChanged(nameof(UnitsImperial));
    }
}
