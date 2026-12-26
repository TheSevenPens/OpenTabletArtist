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
        return store is { Enable: true } ? ButtonOf(store) : 0;
    }

    /// <summary>The stored button, or 0 when there is none or it isn't a number (a hand-edited file).</summary>
    private static int ButtonOf(PluginSettingStore store)
    {
        if (store.Settings?.FirstOrDefault(s => s.Property == PenButtonProperty) is not { HasValue: true } setting) return 0;
        try { return Math.Max(0, setting.GetValue<int>()); }
        catch (Exception) { return 0; }
    }

    /// <summary>
    /// Puts right what a profile edited outside OTA can hold: a gate after Pen Dynamics is moved ahead of it, and
    /// an enabled gate with no usable button is removed. The daemon can't read a button that isn't a number, and
    /// rejects the whole settings document over it.
    /// </summary>
    public static void Repair(Profile profile)
    {
        if (profile.Filters is not { } filters) return;
        int gate = IndexOf(filters, FilterTypeName);
        if (gate < 0) return;
        var store = filters[gate]!;
        if (store.Enable && ButtonOf(store) == 0)
        {
            filters.RemoveAt(gate);
            return;
        }
        int dynamics = IndexOf(filters, PressureCurveProfile.FilterTypeName);
        if (dynamics < 0 || gate < dynamics) return;
        filters.RemoveAt(gate);
        filters.Insert(dynamics, store);
    }

    private static int IndexOf(PluginSettingStoreCollection filters, string path) =>
        filters.ToList().FindIndex(f => f?.Path == path);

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

        int dynamics = IndexOf(filters, PressureCurveProfile.FilterTypeName);
        if (dynamics >= 0) filters.Insert(dynamics, store);
        else filters.Add(store);
    }
}
