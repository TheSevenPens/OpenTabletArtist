using System.Collections.ObjectModel;
using System.Linq;
using Newtonsoft.Json;
using OpenTabletDriver.Desktop;
using OpenTabletDriver.Desktop.Profiles;
using OpenTabletDriver.Desktop.Reflection;

namespace OpenTabletArtist.Services;

/// <summary>
/// Reads/writes the button-gate filter (<see cref="FilterTypeName"/>) on a tablet's profile (#471): the pen
/// presses only while a chosen pen button is held. The filter is in the profile only while the gate is on.
/// It has to run before Pen Dynamics (see the filter), and OTD runs filters in profile order.
/// </summary>
public static class ButtonGateProfile
{
    public const string FilterTypeName = "OpenTabletArtist.Dynamics.ButtonGateFilter";

    /// <summary>The setting's key: the filter's property name, not its display name. OTD matches on that.</summary>
    internal const string PenButtonProperty = "PenButton";

    /// <summary>The button that has to be held, counted from 1 at the tip; 0 when the gate is off.</summary>
    public static int Read(Profile? profile)
    {
        var store = profile?.Filters?.FirstOrDefault(f => f?.Path == FilterTypeName);
        if (store is not { Enable: true }) return 0;
        return store.Settings?.FirstOrDefault(s => s.Property == PenButtonProperty) is { HasValue: true } s
            ? Math.Max(0, s.GetValue<int>()) : 0;
    }

    /// <summary>Gate the pen on <paramref name="penButton"/>, or 0 to take the gate away.</summary>
    public static void Write(Profile profile, int penButton)
    {
        if (profile.Filters is not { } filters) return;

        for (int i = filters.Count - 1; i >= 0; i--)
            if (filters[i]?.Path == FilterTypeName) filters.RemoveAt(i);
        if (penButton <= 0) return;

        // Same trick as PressureCurveProfile: the app doesn't reference the plugin type.
        var store = JsonConvert.DeserializeObject<PluginSettingStore>("{}")!;
        store.Path = FilterTypeName;
        store.Enable = true;
        store.Settings = new ObservableCollection<PluginSetting> { new(PenButtonProperty, penButton) };

        int dynamics = filters.ToList().FindIndex(f => f?.Path == PressureCurveProfile.FilterTypeName);
        if (dynamics >= 0) filters.Insert(dynamics, store);
        else filters.Add(store);
    }
}
