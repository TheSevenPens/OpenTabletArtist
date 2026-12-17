using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json.Linq;
using OpenTabletArtist.Domain;
using OpenTabletArtist.Services;
using OpenTabletDriver.Desktop.Profiles;
using OtdHealth;

namespace OpenTabletArtist.ViewModels;

/// <summary>
/// The OTD plugins on this PC, one <see cref="PluginCard"/> each. The daemon exposes no "list plugins" RPC, so this
/// reads its plugin directory. On Windows the two pen-output plugins come first, whether or not they are installed, with
/// what the health check knows about them.
/// </summary>
public partial class PluginsViewModel : ObservableObject, IDisposable
{
    private readonly IDeviceData _deviceData;
    private readonly PenOutputStatusViewModel? _penOutput;
    private readonly Action? _openVMulti;

    private List<PluginInfo> _found = [];
    private bool _searched;

    [ObservableProperty] private IReadOnlyList<PluginCard> _cards = [];
    /// <summary>Why the list is short, when it is: there are no plugins, or their folder can't be read.</summary>
    [ObservableProperty] private string _emptyMessage = "";

    /// <summary>The two pen-output plugins are Windows plugins, so what is said about them is too.</summary>
    public bool HasPenOutput => _penOutput != null;

    /// <param name="penOutput">Both pen-output methods' status and plugins. Null off Windows: the composition root
    /// makes that call so the OS check stays in one place.</param>
    /// <param name="openVMulti">Opens the vmulti tab, from the Windows Ink plugin.</param>
    public PluginsViewModel(IDeviceData deviceData, PenOutputStatusViewModel? penOutput = null, Action? openVMulti = null)
    {
        _penOutput = penOutput;
        _openVMulti = openVMulti;
        _deviceData = deviceData;
        _deviceData.DataLoaded += Scan;
        _deviceData.PropertyChanged += OnDeviceDataChanged;
        if (_penOutput != null)
        {
            _penOutput.PropertyChanged += OnPenOutputChanged;
            foreach (var plugin in PenPlugins()) plugin.PropertyChanged += OnPenPluginChanged;
        }
        Scan();
    }

    private IEnumerable<PenPluginViewModel> PenPlugins() => _penOutput == null ? []
        : new[] { _penOutput.WindowsInkPlugin, _penOutput.PenPointerPlugin }.OfType<PenPluginViewModel>();

    // A tablet may have moved to another output mode.
    private void OnDeviceDataChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IDeviceData.Profiles)) ShowCards();
    }

    private void OnPenOutputChanged(object? sender, PropertyChangedEventArgs e) => ShowCards();

    // Installed, updated or removed from its card.
    private void OnPenPluginChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PenPluginViewModel.PluginInstalled) or nameof(PenPluginViewModel.PluginVersion)) Scan();
    }

    [RelayCommand]
    private void OpenVMulti() => _openVMulti?.Invoke();

    /// <summary>Open the daemon's plugin folder in File Explorer.</summary>
    [RelayCommand]
    private void Browse()
    {
        Services.PlatformShell.RevealInFileManager(_deviceData.PluginDirectory);
    }

    /// <summary>Look at the plugin folder again, for a plugin added or removed by hand.</summary>
    [RelayCommand]
    private void Refresh()
    {
        foreach (var plugin in PenPlugins()) plugin.ReadFromDisk();
        Scan();
    }

    private void Scan()
    {
        var dir = _deviceData.PluginDirectory;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            EmptyMessage = "Plugin directory not available (is the daemon connected?).";
            _found = [];
            _searched = false;
            ShowCards();
            return;
        }

        var list = new List<PluginInfo>();
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(dir).OrderBy(Path.GetFileName))
            {
                var dlls = SafeEnumerateDlls(folder);
                var name = Path.GetFileName(folder);
                // The manifest first: PluginVersion is the RELEASE version the plugin's author publishes,
                // and the number every other surface quotes — the plugin's own install and update actions
                // read the same file. An assembly version is a different thing that often never moves
                // between releases (Windows Ink 0.5.2 still stamps its DLL 0.4.2.0).
                var manifest = Manifest(folder);
                list.Add(new PluginInfo(name, manifest.Version ?? Version(PluginInventory.PluginDll(name, dlls)),
                    manifest.Description ?? "", dlls.Select(d => Path.GetFileNameWithoutExtension(d)).ToList()));
            }
        }
        catch { /* best-effort listing */ }

        EmptyMessage = list.Count == 0 ? "No plugins installed." : "";
        _found = list;
        _searched = true;
        ShowCards();
    }

    private void ShowCards()
    {
        var cards = new List<PluginCard>();
        if (_penOutput != null)
        {
            // Windows Ink first, because it is the default and the proven method.
            cards.Add(PenOutputCard(PenOutputBackend.VMultiWindowsInk, _penOutput.WindowsInk, _penOutput.WindowsInkPlugin,
                "Sends pressure and tilt to your apps, through the VMulti driver."));
            cards.Add(PenOutputCard(PenOutputBackend.PenPointer, _penOutput.PenPointer, _penOutput.PenPointerPlugin,
                "Sends pressure and tilt to your apps, through the virtual pen built into Windows. Needs no driver."));
        }
        cards.AddRange(_found.Where(p => cards.All(c => c.Name != p.Name)).ToList()
            .Select(p => PluginCard.For(p, TabletsUsing(p))));
        if (!cards.SequenceEqual(Cards)) Cards = cards;
    }

    private PluginCard PenOutputCard(PenOutputBackend method, PenOutputStatus status, object plugin, string about)
    {
        var name = PenOutput.PluginName(method);
        return PluginCard.ForPenOutput(name, about, status, _found.FirstOrDefault(p => p.Name == name), _searched, plugin);
    }

    /// <summary>The connected tablets with one of the plugin's output modes or filters on.</summary>
    private List<string> TabletsUsing(PluginInfo plugin) =>
        _deviceData.Profiles.Where(t => t.IsDetected && EnabledTypes(t.Profile)
                .Any(type => plugin.Assemblies.Any(a => PluginInventory.PathBelongsToAssembly(a, type))))
            .Select(t => t.Tablet).Distinct().ToList();

    private static IEnumerable<string> EnabledTypes(Profile profile)
    {
        if (profile.OutputMode is { Enable: true, Path: { } mode }) yield return mode;
        foreach (var f in profile.Filters ?? [])
            if (f is { Enable: true, Path: { } filter }) yield return filter;
    }

    private static IReadOnlyList<string> SafeEnumerateDlls(string folder)
    {
        try { return Directory.EnumerateFiles(folder, "*.dll").ToList(); }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>What a plugin folder's metadata.json says, each null when there is no manifest, it can't be read, or it
    /// doesn't say. Parsed loosely rather than through OTD's PluginMetadata so a hand-made or partial manifest still
    /// yields a version.</summary>
    private static (string? Version, string? Description) Manifest(string folder)
    {
        var path = Path.Combine(folder, "metadata.json");
        if (!File.Exists(path)) return default;
        try
        {
            var manifest = JObject.Parse(File.ReadAllText(path));
            string? Text(string key) => manifest[key]?.ToString() is { } s && !string.IsNullOrWhiteSpace(s) ? s : null;
            return (Text("PluginVersion"), Text("Description"));
        }
        catch { return default; }
    }

    private static string Version(string? dll)
    {
        if (string.IsNullOrEmpty(dll)) return "";
        try { return AssemblyName.GetAssemblyName(dll).Version?.ToString() ?? ""; }
        catch { return ""; }
    }

    public void Dispose()
    {
        _deviceData.DataLoaded -= Scan;
        _deviceData.PropertyChanged -= OnDeviceDataChanged;
        if (_penOutput == null) return;
        _penOutput.PropertyChanged -= OnPenOutputChanged;
        foreach (var plugin in PenPlugins()) plugin.PropertyChanged -= OnPenPluginChanged;
    }
}
